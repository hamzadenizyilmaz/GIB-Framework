import { api } from './api.js';

export const LOCAL_BRIDGE_URL = 'http://127.0.0.1:18543';
export const GIB_OFFICIAL_SIGNER_URL = 'https://localhost:8543';

async function bridgeFetch(url, options = {}, timeoutMs = 4500) {
  const controller = new AbortController();
  const timer = setTimeout(() => controller.abort(), timeoutMs);
  try {
    const res = await fetch(url, {
      ...options,
      signal: controller.signal,
      headers: {
        'Content-Type': 'application/json',
        ...(options.headers || {}),
      },
    });
    const text = await res.text();
    let body = null;
    try {
      body = text ? JSON.parse(text) : null;
    } catch {
      body = { message: text };
    }
    if (!res.ok) {
      throw new Error(body?.message || `Yerel köprü hatası (HTTP ${res.status}).`);
    }
    return body;
  } finally {
    clearTimeout(timer);
  }
}

export async function checkLocalBridge(baseUrl = LOCAL_BRIDGE_URL) {
  try {
    const info = await bridgeFetch(`${baseUrl}/health`, { method: 'GET' }, 2500);
    return { available: Boolean(info?.ok), info };
  } catch {
    return { available: false, info: null };
  }
}

export async function checkGibOfficialSigner(url = GIB_OFFICIAL_SIGNER_URL) {
  const controller = new AbortController();
  const timer = setTimeout(() => controller.abort(), 2000);
  try {
    // mode: 'no-cors' detects whether localhost:8543 accepts TLS/HTTP connections without requiring CORS headers.
    await fetch(url, { mode: 'no-cors', signal: controller.signal });
    return { available: true };
  } catch {
    return { available: false };
  } finally {
    clearTimeout(timer);
  }
}

export async function listBridgeCertificates(baseUrl = LOCAL_BRIDGE_URL) {
  const res = await bridgeFetch(`${baseUrl}/certificates`, { method: 'GET' }, 6000);
  return Array.isArray(res?.items) ? res.items : [];
}

export async function testBridgeSign(thumbprint, storeLocation, baseUrl = LOCAL_BRIDGE_URL) {
  // Longer timeout because Windows / AKIS USB smart card PIN dialog waits for user input.
  return bridgeFetch(`${baseUrl}/test-sign`, {
    method: 'POST',
    body: JSON.stringify({ thumbprint, storeLocation }),
  }, 120000);
}

export async function signDataWithBridge(thumbprint, storeLocation, dataBase64, baseUrl = LOCAL_BRIDGE_URL) {
  return bridgeFetch(`${baseUrl}/sign-data`, {
    method: 'POST',
    body: JSON.stringify({ thumbprint, storeLocation, dataBase64 }),
  }, 120000);
}

/**
 * Aktif Web E-İmza / Mali Mühür bağlantısını kullanarak faturayı XAdES-BES ile imzalar.
 * - Yerel PC USB Köprüsü bağlıysa: Prepare → USB Token (PIN) → Complete akışını çalıştırır (özel anahtar USB'den çıkmaz).
 * - Windows Deposu / PFX Oturumu / Sunucu Sertifikası bağlıysa: doğrudan /v3/api/esign/invoices/{id}/sign çağırır.
 */
export async function signInvoiceWithESign(invoiceId) {
  const status = await api.get('/v3/api/esign/status');
  const sess = status?.session;

  if (sess?.connected && sess.source === 'LocalBridge') {
    const bridgeUrl = sess.bridgeUrl || LOCAL_BRIDGE_URL;
    const certs = await listBridgeCertificates(bridgeUrl);
    const cert = certs.find((c) => c.thumbprint === sess.thumbprint);
    if (!cert?.certificateBase64) {
      throw Object.assign(new Error('Bağlı USB Mali Mühür / E-İmza sertifikası yerel bilgisayarda bulunamadı. USB token takılı mı?'), {
        code: 'SIGN_CERT_NOT_FOUND',
      });
    }

    const prep = await api.post(`/v3/api/esign/invoices/${invoiceId}/prepare`, {
      certificateBase64: cert.certificateBase64,
    });

    try {
      const signed = await signDataWithBridge(sess.thumbprint, sess.storeLocation, prep.signedInfoBase64, bridgeUrl);
      return await api.post(`/v3/api/esign/invoices/${invoiceId}/complete`, {
        signatureValueBase64: signed.signatureValueBase64,
      });
    } catch (err) {
      await api.post(`/v3/api/esign/invoices/${invoiceId}/cancel-prepare`, {
        reason: err?.message || 'İstemci USB imzalama iptal edildi.',
      }).catch(() => {});
      throw err;
    }
  }

  return api.post(`/v3/api/esign/invoices/${invoiceId}/sign`);
}
