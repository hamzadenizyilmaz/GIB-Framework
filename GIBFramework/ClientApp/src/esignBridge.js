import { api } from './api.js';

export const LOCAL_BRIDGE_URL = 'http://127.0.0.1:18543';
export const GIB_OFFICIAL_SIGNER_URL = 'https://localhost:8543';

const TOKEN_KEY = 'gib-bridge-token';
const BATCH = 20;
const CONSENT_TIMEOUT = 180000;

const readToken = () => {
  try {
    return localStorage.getItem(TOKEN_KEY) || '';
  } catch {
    return '';
  }
};

const writeToken = (value) => {
  try {
    if (value) localStorage.setItem(TOKEN_KEY, value);
    else localStorage.removeItem(TOKEN_KEY);
  } catch {
    // Depolama kapalıysa eşleşme yalnız bu sayfa açıkken geçerli kalır.
  }
};

const fail = (message, code) => Object.assign(new Error(message), { code });

async function bridgeFetch(path, { method = 'GET', body, timeout = 6000 } = {}) {
  const controller = new AbortController();
  const timer = setTimeout(() => controller.abort(), timeout);
  try {
    const token = readToken();
    const response = await fetch(LOCAL_BRIDGE_URL + path, {
      method,
      signal: controller.signal,
      headers: { ...(body ? { 'Content-Type': 'application/json' } : {}), ...(token ? { 'X-GIB-Bridge-Token': token } : {}) },
      body: body ? JSON.stringify(body) : undefined,
    });
    const reply = await response.json().catch(() => null);
    if (response.ok) return reply;
    if (response.status === 401) writeToken('');
    if (response.status === 404 && path === '/pair') throw fail('Masaüstü uygulaması eski sürüm. 7.5.5 veya sonrasını kurun.', 'BRIDGE_OUTDATED');
    throw fail(reply?.message || `Yerel köprü hatası (HTTP ${response.status}).`, reply?.code);
  } catch (error) {
    if (error.code) throw error;
    throw fail(controller.signal.aborted ? 'Masaüstü uygulaması zamanında yanıt vermedi.' : 'Masaüstü uygulamasına ulaşılamadı. Bu bilgisayarda açık olduğunu denetleyin.', 'BRIDGE_UNREACHABLE');
  } finally {
    clearTimeout(timer);
  }
}

export async function checkLocalBridge() {
  try {
    const info = await bridgeFetch('/health', { timeout: 2500 });
    return { available: Boolean(info?.ok), paired: Boolean(info?.paired), info };
  } catch {
    return { available: false, paired: false, info: null };
  }
}

export async function checkGibOfficialSigner() {
  const controller = new AbortController();
  const timer = setTimeout(() => controller.abort(), 2000);
  try {
    await fetch(GIB_OFFICIAL_SIGNER_URL, { mode: 'no-cors', signal: controller.signal });
    return { available: true };
  } catch {
    return { available: false };
  } finally {
    clearTimeout(timer);
  }
}

export async function pairBridge() {
  const reply = await bridgeFetch('/pair', { method: 'POST', body: {}, timeout: CONSENT_TIMEOUT });
  writeToken(reply.token);
  return reply;
}

export async function unpairBridge() {
  try {
    await bridgeFetch('/unpair', { method: 'POST', body: {} });
  } finally {
    writeToken('');
  }
}

export async function listBridgeCertificates() {
  const reply = await bridgeFetch('/certificates', { timeout: 10000 });
  return reply?.items || [];
}

export const testBridgeSign = (thumbprint, storeLocation) =>
  bridgeFetch('/test-sign', { method: 'POST', body: { thumbprint, storeLocation }, timeout: CONSENT_TIMEOUT });

export async function registerBridgeDevice(info, certificates) {
  const usable = certificates.filter((c) => c.hasPrivateKey && c.ownerTaxId).slice(0, 50);
  const reply = await api.post('/v3/api/esign/devices/heartbeat', {
    deviceId: info.deviceId,
    name: info.machine,
    appVersion: info.version,
    certificates: usable.map((c) => ({ thumbprint: c.thumbprint, subject: c.subject.slice(0, 500), ownerTaxId: c.ownerTaxId, algorithm: c.algorithm, validFrom: c.validFrom, validTo: c.validTo })),
  });
  if (!reply.accepted) throw fail('Bu bilgisayarın kaydı kaldırılmış. Bağlı cihazlar listesinden yeniden izin verin.', 'SIGN_DEVICE_REVOKED');
  return reply;
}

export const connectBridgeCertificate = (certificate) =>
  api.post('/v3/api/esign/connect-bridge', {
    bridgeUrl: LOCAL_BRIDGE_URL,
    thumbprint: certificate.thumbprint,
    storeLocation: certificate.storeLocation,
    subject: certificate.subject,
    issuer: certificate.issuer,
    serialNumber: certificate.serialNumber,
    ownerTaxId: certificate.ownerTaxId || null,
    validFrom: certificate.validFrom,
    validTo: certificate.validTo,
    certificate: certificate.certificateBase64,
  });

async function signBridgeBatch(session, certificate, deviceId, invoices) {
  const results = [];
  const prepared = [];
  for (const { id, label } of invoices) {
    try {
      const reply = await api.post(`/v3/api/esign/invoices/${id}/prepare`, { certificateBase64: certificate.certificateBase64 });
      prepared.push({ id, dataBase64: reply.signedInfoBase64, label: [reply.documentNumber, label].filter(Boolean).join(' · ') });
    } catch (error) {
      results.push({ invoiceId: id, signed: false, message: error.message, code: error.code });
    }
  }
  if (!prepared.length) return { results, stopped: false };

  let reply;
  try {
    reply = await bridgeFetch('/sign-batch', { method: 'POST', body: { thumbprint: session.thumbprint, storeLocation: session.storeLocation, items: prepared }, timeout: CONSENT_TIMEOUT + prepared.length * 10000 });
  } catch (error) {
    reply = { ok: false, items: prepared.map(({ id }) => ({ id, ok: false, message: error.message })), code: error.code };
  }

  for (const { id, ok, signatureValueBase64, message } of reply.items) {
    try {
      if (!ok) {
        await api.post(`/v3/api/esign/invoices/${id}/cancel-prepare`, { reason: message }).catch(() => {});
        results.push({ invoiceId: id, signed: false, message, code: reply.code });
        continue;
      }
      const invoice = await api.post(`/v3/api/esign/invoices/${id}/complete`, { signatureValueBase64, deviceId });
      results.push({ invoiceId: id, signed: true, documentNumber: invoice.documentNumber });
    } catch (error) {
      results.push({ invoiceId: id, signed: false, message: error.message, code: error.code });
    }
  }
  return { results, stopped: !reply.ok };
}

export async function signInvoices(invoices, onProgress = () => {}) {
  const { session } = await api.get('/v3/api/esign/status');
  const results = [];
  const local = session?.connected && session.source === 'LocalBridge';
  let certificate;
  let info;
  if (local) {
    info = await bridgeFetch('/health');
    const certificates = await listBridgeCertificates();
    certificate = certificates.find((c) => c.thumbprint === session.thumbprint);
    if (!certificate) throw fail('Bağlı mali mühür veya e-imza bu bilgisayarda bulunamadı. Kart takılı mı?', 'SIGN_CERT_NOT_FOUND');
    await registerBridgeDevice(info, certificates);
  }

  for (let start = 0; start < invoices.length; start += BATCH) {
    const batch = invoices.slice(start, start + BATCH);
    const reply = local
      ? await signBridgeBatch(session, certificate, info.deviceId, batch)
      : { results: await api.post('/v3/api/esign/queue/sign', { invoiceIds: batch.map((i) => i.id) }) };
    results.push(...reply.results);
    onProgress(results.length, invoices.length);
    if (reply.stopped || reply.results.length < batch.length) break;
  }
  return results;
}

export async function signInvoiceWithESign(invoiceId) {
  const [result] = await signInvoices([{ id: invoiceId }]);
  if (!result.signed) throw fail(result.message, result.code);
  return result;
}
