const { chromium } = require('playwright-core');
const assert = require('node:assert/strict');
const fs = require('node:fs');
const http = require('node:http');
const path = require('node:path');
const allRoutes = [
  '/login',
  '/change-password',
  '/',
  '/invoices',
  '/invoices/new',
  '/invoices/:id',
  '/incoming',
  '/gib-portal',
  '/gib-portal/documents',
  '/customers',
  '/products',
  '/settings',
  '/settings/company',
  '/settings/invoice',
  '/settings/notes',
  '/settings/banks',
  '/settings/numbering',
  '/settings/users',
  '/settings/roles',
  '/settings/api-keys',
  '/settings/locations',
  '/settings/account',
  '/settings/security',
  '/settings/security/ip-access',
  '/settings/certificate',
  '/settings/appearance',
  '/settings/system',
  '/settings/system-settings',
  '/efatura-portal',
  '/reports',
  '/documents',
  '/settings/email',
  '/settings/sms',
  '/settings/templates',
  '/settings/messages',
  '/settings/integrations',
  '/settings/integrations/:id',
  '/settings/audit',
  '/settings/tax-offices',
  '/settings/gib-portal',
  '/settings/developers',
  '/settings/tenants',
  '/settings/announcements',
  '/developers',
  '/compliance',
  '/tax-offices',
];
let base = process.env.IVORY_BASE_URL;

async function serveBuild() {
  const root = path.resolve(__dirname, '../../wwwroot/app');
  assert.ok(fs.existsSync(path.join(root, 'index.html')), 'Panel derlenmemiş. Önce "npm run build" çalıştırın.');
  const types = { '.html': 'text/html; charset=utf-8', '.js': 'text/javascript', '.css': 'text/css', '.svg': 'image/svg+xml', '.woff2': 'font/woff2', '.woff': 'font/woff', '.jpg': 'image/jpeg', '.png': 'image/png' };
  const server = http.createServer((request, response) => {
    const name = decodeURIComponent(new URL(request.url, 'http://127.0.0.1').pathname).replace(/^\/app\/?/, '') || 'index.html';
    const file = path.join(root, name);
    if (!file.startsWith(root) || !fs.existsSync(file) || !fs.statSync(file).isFile()) {
      response.writeHead(404).end();
      return;
    }
    response.writeHead(200, { 'Content-Type': types[path.extname(file)] || 'application/octet-stream' });
    fs.createReadStream(file).pipe(response);
  });
  await new Promise((resolve) => server.listen(0, '127.0.0.1', resolve));
  base = `http://127.0.0.1:${server.address().port}/app/`;
  return server;
}

async function launch() {
  if (process.env.IVORY_BROWSER) return chromium.launch({ executablePath: process.env.IVORY_BROWSER });
  for (const channel of ['chrome', 'msedge', undefined]) {
    try {
      return await chromium.launch({ channel });
    } catch (error) {
      if (!channel) throw error;
    }
  }
}

const emptyLists = new Set([
  '/v3/api/announcements/active', '/v3/api/announcements', '/v3/api/api-keys', '/v3/api/cargo/carriers', '/v3/api/cargo/shipments', '/v3/api/customers',
  '/v3/api/incoming-invoices', '/v3/api/integrations', '/v3/api/integrations/example/deliveries', '/v3/api/locations/provinces/34/districts',
  '/v3/api/documents-archive', '/v3/api/messaging/custom-templates', '/v3/api/orders', '/v3/api/products', '/v3/api/tax-offices', '/v3/api/tenants/current/sequences', '/v3/api/users',
]);
const systemSettings = {
  app: { productName: 'GIB Framework', publicUrl: 'https://panel.example.invalid', invoiceViewUrl: '', isolateInvoiceDomain: true, exemptPublicInvoiceFromIpList: true, allowedHosts: 'panel.example.invalid', swaggerEnabled: false },
  gibPortal: { enabled: false, allowProduction: false, requestTimeoutSeconds: 30, sessionIdleMinutes: 20, productionBaseUrl: '', testBaseUrl: '' },
  providers: { active: 'Sandbox', portalOnly: true, gibDirectEnabled: false, requestTimeoutSeconds: 30, ublRequireSchemaValidation: true, gibDirectEnvironment: 'Test' },
  signing: { mode: 'WindowsStore', thumbprint: '', storeLocation: 'LocalMachine', requireMakerChecker: true },
  workers: { dispatcherEnabled: true, dispatcherIntervalSeconds: 5, reconciliationEnabled: true, reconciliationIntervalMinutes: 1, inDoubtGraceMinutes: 5, legalSourceWatcherEnabled: false, legalSourceWatcherIntervalHours: 24, certificateMonitorEnabled: true, messagingWorkerEnabled: true, messagingWorkerIntervalSeconds: 10, messagingBatchSize: 20, messagingMaxAttempts: 6, smtpTimeoutSeconds: 30, netgsmBaseUrl: 'https://api.netgsm.com.tr', locationsSyncEnabled: false, locationsRequestDelaySeconds: 3, locationsRetryAfterLimitHours: 6, taxOfficesAutoLoad: false },
  eFatura: { directoryPath: '', allowProductionLogin: false, enabled: true, productionLoginUrl: '', testLoginUrl: '' },
};

const updatePolicy = { mode: 'Approval', channel: 'Stable', checkIntervalHours: 12, windowStart: '02:00', windowMinutes: 120, windowDays: ['Sunday'] };
const updateBase = {
  installedVersion: '7.5.5', availability: 'UpToDate', candidateVersion: null, lastSuccessAt: '2026-12-27T09:00:00Z', checkFailed: false, maintenance: false, enabled: true, problem: null, policy: updatePolicy,
  checking: false, retryAt: null, error: null, candidate: null, staged: null, stage: null, trustConfigured: true, helper: { available: true, version: '7.5.5', problem: null },
  nextWindow: { start: '2026-12-27T23:00:00Z', end: '2026-12-28T01:00:00Z' }, previousVersion: null, job: null,
};
const updateCandidate = { releaseId: 756, version: '7.5.6', tag: 'v7.5.6', prerelease: false, notes: '<img src=x onerror="window.__xss=1"> Düzeltmeler', publishedAt: '2026-12-27T00:00:00Z', packageProblem: null };
const updateJob = { id: 'job-1', kind: 'Install', version: '7.5.6', fromVersion: '7.5.5', automatic: false, notBefore: '2026-12-27T00:00:00Z', phase: 'Draining', progress: 35, errorCode: null, message: null, finished: false, history: [] };
let updates = updateBase;
let restarting = false;
const updateCalls = [];

const certificate = { thumbprint: 'A'.repeat(40), storeLocation: 'CurrentUser', subject: 'SERIALNUMBER=1234567890, CN=IVORY Mali Mühür', commonName: 'IVORY Mali Mühür', issuer: 'CN=Mali Mühür ESHS', serialNumber: '01', ownerTaxId: '1234567890', category: 'Mali Mühür', algorithm: 'EC P-384', validFrom: '2026-01-01T00:00:00Z', validTo: '2028-01-01T00:00:00Z', hasPrivateKey: true, isValidNow: true, daysLeft: 370, certificateBase64: 'Q0VSVA==' };
const signingJob = (n, extra = {}) => ({ id: `job-${n}`, invoiceId: `inv-${n}`, status: 'Waiting', channel: null, attempts: 0, nextAttemptAt: null, deviceId: null, signerSubject: null, signedBy: null, errorCode: null, error: null, requestedBy: 'test', createdAt: '2026-12-28T08:00:00Z', updatedAt: '2026-12-28T08:00:00Z', completedAt: null, documentNumber: null, draftNumber: `TSL-${n}`, customerTitle: `Alıcı ${n}`, documentType: 'EArsiv', issueDate: '2026-12-28', payableAmount: 120, currency: 'TRY', ...extra });
const signing = {
  session: { connected: false }, open: [signingJob(1), signingJob(2), signingJob(3)], devices: [], calls: [], cardPresent: true, consent: true, token: null,
  policy: { method: 'Device', serverKey: null, keyApprovedBy: null, keyApprovedAt: null, autoApprove: false, autoApproveLimit: null, updatedBy: null, updatedAt: null },
};

function signingApi(path, method, body, query) {
  if (method === 'POST') signing.calls.push([path, body]);
  const invoice = /^\/invoices\/([^/]+)\/(prepare|complete|cancel-prepare)$/.exec(path);
  if (invoice) {
    const [, id, step] = invoice;
    if (step === 'prepare') return [200, { invoiceId: id, documentNumber: `IVA-${id}`, signedInfoBase64: Buffer.from(id).toString('base64') }];
    if (step === 'complete') signing.open = signing.open.filter((j) => j.invoiceId !== id);
    return [200, { id, documentNumber: `IVA-${id}` }];
  }
  switch (path) {
    case '/status': return [200, { session: signing.session, serverDefault: { configured: false }, canSign: true, isWindowsHost: true, isPlatformAdmin: true, allowDevCertificate: false, tenantTaxId: '1234567890' }];
    case '/certificates': return [200, { isWindowsHost: true, tenantTaxId: null, items: [] }];
    case '/policy': if (method === 'POST') Object.assign(signing.policy, body, { updatedBy: 'test', updatedAt: '2026-12-28T09:00:00Z' }); return [200, { ...signing.policy }];
    case '/queue': {
      const items = query.get('view') === 'open' ? signing.open : query.get('view') === 'errors' ? [signingJob(9, { status: 'Failed', attempts: 8, errorCode: 'SIGN_CERT_INVALID', error: 'Sertifikanın süresi dolmuş.' })]
        : [signingJob(8, { status: 'Signed', channel: 'ServerKey', signedBy: 'system', signerSubject: 'CN=IVORY Mali Mühür', documentNumber: 'IVA2026000000008', completedAt: '2026-12-28T09:00:00Z' })];
      return [200, { items, total: items.length, page: 1, pageSize: 25 }];
    }
    case '/devices': return [200, signing.devices];
    case '/devices/heartbeat': signing.devices = [{ id: body.deviceId, name: body.name, userId: 'test', appVersion: body.appVersion, certificates: body.certificates, lastSeenAt: '2026-12-28T09:00:00Z', revokedAt: null, online: true }]; return [200, { accepted: true, method: 'Device', queue: { waiting: 3, signing: 0, failed: 0 } }];
    case '/connect-bridge': signing.session = { ...body, connected: true, source: 'LocalBridge', commonName: 'IVORY Mali Mühür', category: 'Mali Mühür', daysLeft: 370, matchesTenantTaxId: true }; return [200, signing.session];
    case '/certificate-check': return [200, { subject: certificate.subject, thumbprint: certificate.thumbprint, algorithm: 'EC P-384', ownerTaxId: '1234567890', matchesTaxId: true, validFrom: certificate.validFrom, validTo: certificate.validTo, inValidityPeriod: true, chainTrusted: true, revocation: 'Good', revocationSource: 'OCSP', checkedAt: '2026-12-28T09:00:00Z', problems: [] }];
    case '/server-keys': return [200, { certificates: [{ key: { mode: 'Pkcs11', thumbprint: certificate.thumbprint, storeLocation: null, module: 'hsm-1' }, certificate: { ...certificate, matchesTenantTaxId: true } }], modules: [{ name: 'hsm-1', available: true, problem: null }, { name: 'hsm-2', available: false, problem: 'HSM PIN\'i reddedildi.' }] }];
    case '/server-key': Object.assign(signing.policy, { serverKey: { mode: 'Pkcs11', thumbprint: body.thumbprint, module: body.module }, keyApprovedBy: 'platform', keyApprovedAt: '2026-12-28T09:00:00Z' }); return [200, { ...signing.policy }];
    case '/server-key/test': return [200, { ready: true, code: null, message: null, certificate: { algorithm: 'EC P-384', revocationSource: 'OCSP' } }];
    default: throw new Error(`Beklenmeyen E-İmza isteği: ${method} ${path}`);
  }
}

async function bridge(route) {
  const request = route.request();
  const path = new URL(request.url()).pathname;
  const headers = { 'access-control-allow-origin': '*', 'access-control-allow-headers': '*' };
  if (request.method() === 'OPTIONS') return route.fulfill({ status: 204, headers });
  const paired = signing.token !== null && request.headers()['x-gib-bridge-token'] === signing.token;
  const reply = (status, json) => route.fulfill({ status, headers, json });
  if (path === '/health') return reply(200, { ok: true, version: '7.5.5', paired, machine: paired ? 'MUHASEBE' : null, deviceId: paired ? 'device-1' : null });
  if (path === '/pair') {
    if (!signing.consent) return reply(403, { code: 'BRIDGE_REFUSED', message: 'İstek masaüstünde reddedildi.' });
    signing.token = 'test-token';
    return reply(200, { ok: true, token: signing.token, machine: 'MUHASEBE' });
  }
  if (!paired) return reply(401, { code: 'BRIDGE_NOT_PAIRED', message: 'Eşleşme gerekli.' });
  if (path === '/certificates') return reply(200, { ok: true, items: [certificate] });
  if (path === '/test-sign') return reply(200, { ok: true, message: 'Kart PIN\'i ve imza doğrulaması başarılı.' });
  assert.equal(path, '/sign-batch');
  const { items } = request.postDataJSON();
  const results = items.map((item, index) => (signing.cardPresent || index === 0 ? { id: item.id, ok: true, signatureValueBase64: 'SU1aQQ==' } : { id: item.id, ok: false, message: 'Kart veya okuyucu çıkarıldı.' }));
  return reply(200, { ok: results.every((i) => i.ok), items: results });
}

const unexpected = new Set();
const tenant = {
  id: 'tenant-a',
  name: 'IVORY Test Firması',
  profile: {
    title: 'IVORY Test Firması',
    city: 'İstanbul',
    taxOffice: 'Test',
    taxId: '1234567890',
  },
};
const policies = [
  'InvoiceRead',
  'InvoiceFullDocument',
  'InvoiceCreate',
  'InvoiceSign',
  'InvoiceApprove',
  'InvoiceTransmit',
  'GibPortal',
  'CompanyManage',
  'SettingsManage',
  'ApiKeyManage',
  'MessagingManage',
  'UserManage',
  'PlatformAdmin',
  'IpAccessManage',
  'BackupManage',
  'SecurityManage',
  'SystemRead',
  'IntegrationManage',
  'AuditRead',
  'IncomingManage',
];
let portalEnabled = false;
let platformAdmin = true;
let reportsBroken = false;
const localUuid = '0f8fad5b-d9cb-469f-a165-70867728950e';
let authMode = 'normal';
let loginMode = 'deny';
let recentAuth = true;
let totpEnabled = false;
const backupCalls = [];
function data(path, method, body) {
  if (path.endsWith('/auth/login')) {
    if (loginMode === 'deny')
      return [
        401,
        {
          code: 'INVALID_CREDENTIALS',
          title: 'Kullanıcı kodu veya şifre hatalı.',
        },
      ];
    if (!body?.totpCode) return [401, { code: 'TOTP_REQUIRED' }];
    authMode = 'password';
    return [
      200,
      {
        accessToken: 'offline-fixture',
        user: { displayName: 'Test', mustChangePassword: true },
      },
    ];
  }
  if (path.endsWith('/auth/permissions'))
    return [
      200,
      {
        roles:
          authMode === 'restricted'
            ? []
            : ['TenantOwner', 'PlatformSuperAdmin'],
        policies: authMode === 'restricted' ? [] : policies.filter((p) => platformAdmin || p !== 'PlatformAdmin'),
        tenantId: tenant.id,
        userId: 'test',
        displayName: 'Test',
        mustChangePassword: authMode === 'password',
        mfaRequired: authMode === 'mfa',
        integratorAvailable: true,
        portalEnabled,
      },
    ];
  if (path.endsWith('/auth/change-password')) {
    authMode = 'normal';
    return [204, null];
  }
  if (path.endsWith('/auth/password-reset-requests'))
    return [200, { message: 'Talep kaydedildi.' }];
  if (path.endsWith('/tenants/current')) return [200, tenant];
  if (path.endsWith('/tenants'))
    return [
      200,
      [
        tenant,
        {
          id: 'tenant-b',
          name: 'İkinci firma',
          isActive: true,
          profile: { taxId: '11111111111' },
        },
      ],
    ];
  if (path.endsWith('/logo-info')) return [200, { hasLogo: false }];
  if (path.endsWith('/invoices/overview'))
    return [
      200,
      [
        {
          currency: 'TRY',
          status: 'Sent',
          month: new Date().toISOString().slice(0, 7),
          amount: 1200,
          count: 2,
        },
      ],
    ];
  if (
    path.includes('/invoices/page') ||
    path.includes('/invoices/tasks/')
  )
    return [200, { items: [], total: 0 }];
  if (path.endsWith('/earsiv-reports')) return [200, reportsBroken ? [] : { items: [], total: 0, page: 1, pageSize: 25 }];
  if (path.endsWith('/audit/events')) return [200, []];
  if (path.endsWith('/audit/verify'))
    return [200, { isValid: true, eventCount: 0, lastHash: 'fixture' }];
  if (path.endsWith('/gib-portal/status') || path.endsWith('/efatura-portal/status'))
    return [200, { connected: false, productionAllowed: false }];
  if (path.endsWith('/locations/status'))
    return [200, { provinces: 81, districts: 900, neighborhoods: 30000 }];
  if (path.endsWith('/compliance/tax-definitions'))
    return [
      200,
      {
        vatRates: [20, 10, 1, 0],
        exemptions: [],
        withholdings: [],
        units: [],
      },
    ];
  if (path.endsWith('/compliance/rules'))
    return [200, { rules: [], ruleSetHash: 'fixture' }];
  if (path === '/v3/api/settings')
    return [
      200,
      method === 'POST'
        ? body
        : {
            defaults: {
              profile: 'TEMELFATURA',
              currency: 'TRY',
              vatRate: 20,
              unitCode: 'C62',
              saveCustomer: true,
            },
            noteTemplates: [],
            bankAccounts: [],
          },
    ];
  if (path.endsWith('/locations/provinces'))
    return [200, [{ id: 34, name: 'İstanbul' }]];
  if (path.endsWith('/roles')) return [200, { roles: [], policies: [] }];
  if (path.endsWith('/api-keys/roles')) return [200, []];
  if (path.endsWith('/integrations/catalog'))
    return [
      200,
      {
        kinds: [
          {
            kind: 'Whmcs',
            label: 'WHMCS',
            category: 'Hosting faturalama',
            icon: 'plug',
            fields: [{ key: 'signingSecret', type: 'generated', label: 'İmza anahtarı' }],
            inbound: true,
          },
        ],
        events: [],
      },
    ];
  if (path.endsWith('/integrations/example'))
    return [
      200,
      {
        kind: 'Whmcs',
        name: 'WHMCS',
        settings: {},
        secrets: {},
        events: [],
        isActive: false,
      },
    ];
  if (path.endsWith('/integrations/example/setup'))
    return [200, { steps: [], inboundUrl: 'https://example.invalid/', hasSigningSecret: true, signingSecret: null, signatureHeader: 'X-GibFramework-Signature' }];
  if (path.endsWith('/messaging/templates')) return [200, []];
  if (path.endsWith('/messaging/settings')) return [200, { smtp: {}, sms: {} }];
  if (path.endsWith('/settings/security'))
    return [200, { policy: {}, platform: { passwordRules: [] } }];
  if (path.endsWith('/settings/ip-access')) return [200, method === 'POST' ? body : { enabled: false, allow: [], deny: [], scope: 'Tenant', clientIp: '127.0.0.1' }];
  if (path === '/v3/api/taxpayers/1234567890') return [200, { inSystem: true, isEFaturaRegistered: true, documentType: 'EFatura', aliases: ['urn:mail:test@example.invalid'] }];
  if (path.endsWith('/system/status'))
    return [
      200,
      {
        application: { version: 'test', environment: 'Development' },
        database: {},
        security: { headers: [] },
        totals: {},
      },
    ];
  if (path.endsWith('/messaging/messages'))
    return [200, { items: [], total: 0 }];
  if (path.endsWith('/invoices/example/pdf')) return [200, 'fixture pdf'];
  if (path.endsWith('/invoices/example/preview'))
    return [200, '<!doctype html><html lang="tr"><body><h1>Örnek fatura</h1></body></html>'];
  if (path.endsWith('/invoices/example/history'))
    return [200, { history: [], actions: [] }];
  if (path.endsWith('/invoices/example'))
    return [
      200,
      {
        id: 'example',
        ettn: localUuid,
        ettnStatus: 'LocalDraft',
        draftNumber: 'TEST-0001',
        status: 'Draft',
        documentType: 'EArsiv',
        currency: 'TRY',
        lines: [],
        notes: [],
        customer: { title: 'Test müşteri' },
        supplier: { title: 'Test satıcı' },
        totals: { vatSubtotals: [], payableAmount: 1200 },
      },
    ];
  if (path.endsWith('/invoices') && method === 'POST')
    return [
      201,
      { id: 'example', draftNumber: 'TEST-0001', documentType: 'EArsiv' },
    ];
  if (path.endsWith('/auth/me'))
    return [200, { displayName: 'Test', roles: ['TenantOwner'], totpEnabled }];
  if (path.endsWith('/auth/reauthenticate')) {
    if (body?.password !== 'dogru') return [403, { code: 'PASSWORD_WRONG', title: 'Mevcut şifre hatalı.' }];
    recentAuth = true;
    return [200, { expiresAt: '2027-01-01T00:00:00Z' }];
  }
  if (path.endsWith('/auth/totp/setup'))
    return body?.password === 'dogru' ? [200, { secret: 'ABCDEFGH', otpAuthUri: 'otpauth://totp/test', qrPngBase64: 'iVBORw0KGgo=' }] : [403, { code: 'PASSWORD_WRONG', title: 'Mevcut şifre hatalı.' }];
  if (path.endsWith('/auth/totp/enable')) {
    totpEnabled = true;
    return [200, { recoveryCodes: ['AAAA-BBBB-CCCC', 'DDDD-EEEE-FFFF'] }];
  }
  if (path.endsWith('/backups/providers')) return [200, [{ kind: 'LocalDisk', label: 'Yerel Disk', description: 'Sunucu diski' }]];
  if (path.endsWith('/backups/configs') && method === 'GET') return [200, []];
  if (path.endsWith('/backups/runs') && method === 'GET') return [200, []];
  if (path.endsWith('/backups/runs')) {
    backupCalls.push(body.encryptionPassphrase);
    if (!recentAuth) return [403, { code: 'REAUTH_REQUIRED', title: 'Bu işlem için şifrenizi yeniden girmelisiniz.' }];
    if (!body.encryptionPassphrase) return [422, { code: 'BACKUP_PASSPHRASE_REQUIRED', title: 'Yedek parolası gerekli.' }];
    return [200, { fileName: 'deneme.gfbak', sizeBytes: 10 }];
  }
  if (path.endsWith('/integrations/example/rotate-secret'))
    return [200, { setup: { steps: [], inboundUrl: 'https://example.invalid/', hasSigningSecret: true, signingSecret: 'gfs_yeni', signatureHeader: 'X-GibFramework-Signature' } }];
  if (method === 'GET' && emptyLists.has(path)) return [200, []];
  if (path.endsWith('/auth/demo')) return [200, { enabled: false }];
  if (path.endsWith('/certificates/current')) return [200, { configured: false, title: 'İmza sertifikası henüz yapılandırılmadı.' }];
  if (path.endsWith('/settings/timestamp')) return [200, { url: null, auth: 'None', userName: null, hasPassword: false }];
  if (path.endsWith('/messaging/messages/stats')) return [200, { sent: 0, failed: 0, pending: 0 }];
  if (path.endsWith('/system/settings')) return [200, systemSettings];
  if (path.endsWith('/system/updates')) return [200, updates];
  if (path.includes('/system/updates/') && method === 'POST') {
    updateCalls.push([path.split('/system/updates/')[1], body]);
    if (path.endsWith('/apply') && body.password !== 'dogru') return [403, { code: 'PASSWORD_WRONG', title: 'Mevcut şifre hatalı.' }];
    if (path.endsWith('/stage')) updates = { ...updates, staged: { releaseId: 756, version: '7.5.6', databaseChange: true } };
    if (path.endsWith('/apply')) updates = { ...updates, job: updateJob };
    return path.endsWith('/settings') ? [200, body] : [202, { jobId: 'job-1' }];
  }
  if (path.endsWith('/auth/logout')) return [204, null];
  unexpected.add(`${method} ${path}`);
  return [501, { code: 'TEST_FIXTURE_MISSING', title: `Testte karşılığı olmayan API çağrısı: ${method} ${path}` }];
}
async function configure(page, loggedIn) {
  if (loggedIn)
    await page.addInitScript(() => {
      if (window.top === window) sessionStorage.setItem('gibframework.token', 'offline-fixture');
    });
  await page.route('http://127.0.0.1:18543/**', bridge);
  await page.route('https://localhost:8543/**', (r) => r.abort('connectionrefused'));
  await page.route('**/v3/api/**', (r) => {
    const q = r.request(),
      p = new URL(q.url()).pathname;
    let body;
    try {
      body = q.postDataJSON();
    } catch {}
    if (!loggedIn && p.endsWith('/auth/permissions')) return r.fulfill({ status: 401, json: { code: 'UNAUTHORIZED' } });
    if (restarting) return r.abort('connectionrefused');
    const [status, out] = p.startsWith('/v3/api/esign/')
      ? signingApi(p.slice('/v3/api/esign'.length).replace(/\/(update|delete)$/, ''), q.method(), body, new URL(q.url()).searchParams)
      : data(p.replace(/\/update$/, ''), q.method(), body);
    if (p.endsWith('/auth/login') && status === 200) loggedIn = true;
    if (p.endsWith('/auth/logout') || (p.endsWith('/auth/change-password') && status < 300)) loggedIn = false;
    if (p.endsWith('/preview')) return r.fulfill({ status, contentType: 'text/html; charset=utf-8', body: out });
    return r.fulfill(out === null ? { status } : { status, json: out });
  });
}
(async () => {
  const server = base ? null : await serveBuild();
  const browser = await launch();
  try {
    const page = await browser.newPage({
      viewport: { width: 1440, height: 920 },
      colorScheme: 'light',
    });
    const failures = [];
    page.on('pageerror', (e) => failures.push(e.message));
    await configure(page, false);
    await page.goto(base + '#/login');
    await page
      .getByRole('heading', { name: 'Hesabınıza giriş yapın' })
      .waitFor();
    await page.getByLabel('Kullanıcı kodu', { exact: true }).fill('test');
    await page.getByLabel('Şifre', { exact: true }).fill('fixture');
    await page.getByRole('button', { name: 'Şifreyi göster' }).click();
    assert.equal(await page.locator('#password').getAttribute('type'), 'text');
    await page.getByRole('button', { name: 'Güvenli giriş yap' }).click();
    await page.getByText('Kullanıcı kodu veya şifre hatalı.').waitFor();
    loginMode = 'mfa';
    await page.getByLabel('Şifre', { exact: true }).fill('fixture');
    await page.getByRole('button', { name: 'Güvenli giriş yap' }).click();
    await page.getByLabel('Doğrulama veya kurtarma kodu').fill('123456');
    await page.getByRole('button', { name: 'Güvenli giriş yap' }).click();
    await page
      .getByRole('heading', { name: 'Şifre değiştir', exact: true })
      .waitFor({ timeout: 5000 })
      .catch(async (e) => {
        console.log(
          page.url(),
          await page.locator('body').innerText(),
          failures,
        );
        throw e;
      });
    await page.getByLabel('Mevcut şifre', { exact: true }).fill('fixture');
    await page.getByLabel('Yeni şifre', { exact: true }).fill('Fixture12345');
    await page
      .getByLabel('Yeni şifre (tekrar)', { exact: true })
      .fill('Fixture12345');
    await page.getByRole('button', { name: 'Şifreyi değiştir' }).click();
    await page
      .getByRole('heading', { name: 'Hesabınıza giriş yapın' })
      .waitFor();
    await page.getByRole('button', { name: 'Şifremi unuttum' }).click();
    await page.getByRole('dialog').getByLabel('Kullanıcı kodu').fill('test');
    await page.getByRole('button', { name: 'Talep gönder' }).click();
    await page.getByText('Talep kaydedildi.').waitFor();
    await page.keyboard.press('Escape');
    await page.getByRole('dialog').waitFor({ state: 'hidden' });
    console.log(
      'PASS login failure, password visibility, MFA, forced password change and reset',
    );
    for (const width of [360, 390, 768, 1024, 1280, 1440, 1920]) {
      await page.setViewportSize({ width, height: 920 });
      assert.equal(
        await page.evaluate(
          () => document.documentElement.scrollWidth > innerWidth,
        ),
        false,
        'login ' + width,
      );
    }
    const app = await browser.newPage({
      viewport: { width: 1440, height: 920 },
      colorScheme: 'light',
    });
    app.on('pageerror', (e) => failures.push(e.message));
    await configure(app, true);
    await app.goto(base + '#/');
    await app.getByRole('heading', { name: 'Genel bakış' }).waitFor();
    await app
      .getByRole('img', { name: /Oca|Ara|Kas|Tem/ })
      .first()
      .waitFor();
    const nav = app.getByRole('navigation', { name: 'Ana menü' });
    await nav.getByRole('button', { name: 'Faturalar', exact: true }).click();
    await nav.getByRole('link', { name: 'Yeni Fatura', exact: true }).first().focus();
    await app.keyboard.press('Escape');
    assert.equal(
      await nav
        .getByRole('button', { name: 'Faturalar', exact: true })
        .getAttribute('aria-expanded'),
      'false',
    );
    await nav.getByRole('button', { name: 'Kayıtlar', exact: true }).click();
    await app.getByRole('heading', { name: 'Genel bakış' }).click();
    assert.equal(
      await nav
        .getByRole('button', { name: 'Kayıtlar', exact: true })
        .getAttribute('aria-expanded'),
      'false',
    );
    await app.getByLabel('Faturalarda ara').fill('IVORY-42');
    const request = app.waitForRequest(
      (r) => r.url().includes('/invoices/page') && r.url().includes('IVORY-42'),
    );
    await app.getByLabel('Faturalarda ara').press('Enter');
    await request;
    await nav.getByRole('button', { name: 'Hesabım', exact: true }).click();
    await nav
      .getByRole('combobox', { name: 'Firma seç' })
      .selectOption('tenant-b');
    await app.waitForFunction(
      () => sessionStorage.getItem('gibframework.tenant') === 'tenant-b',
    );
    await app
      .getByRole('heading', { name: 'Faturalar', exact: true })
      .waitFor();
    console.log(
      'PASS header search, outside click, Escape and tenant selection',
    );
    for (const target of [
      '#/',
      '#/settings',
      '#/settings/company',
      '#/invoices',
      '#/invoices/new',
    ]) {
      await app.goto(base + target);
      await app.locator('main h1').first().waitFor({ timeout: 10000 });
      for (const width of [360, 390, 768, 1024, 1200, 1280, 1351, 1366, 1440, 1920]) {
        await app.setViewportSize({ width, height: 920 });
        assert.equal(
          await app.evaluate(
            () => document.documentElement.scrollWidth > innerWidth,
          ),
          false,
          target + ' ' + width,
        );
        if (width >= 1200) {
          const navBounds = await nav.locator('.app-primary-nav').boundingBox();
          const toolsBounds = await nav.locator('.app-nav-tools').boundingBox();
          assert.ok(navBounds.x + navBounds.width <= toolsBounds.x, `Header overlaps at ${width}px`);
        }
      }
    }
    await app.setViewportSize({ width: 390, height: 920 });
    await app.goto(base + '#/');
    await nav.getByRole('button', { name: 'Menüyü aç/kapat' }).click();
    await nav.getByRole('link', { name: 'Ayarlar', exact: true }).waitFor();
    await app.keyboard.press('Escape');
    assert.equal(
      await nav
        .getByRole('button', { name: 'Menüyü aç/kapat' })
        .getAttribute('aria-expanded'),
      'false',
    );
    console.log(
      'PASS responsive checks at 7 widths across 6 screens and mobile navigation',
    );
    await app.goto(base + '#/invoices/new');
    await app.locator('#title').waitFor();
    await app.locator('#taxId').fill('1234567890');
    const lookup = app.waitForResponse((r) => new URL(r.url()).pathname === '/v3/api/taxpayers/1234567890');
    await app.locator('#taxId').blur();
    const taxpayer = await (await lookup).json();
    assert.deepEqual([taxpayer.inSystem, taxpayer.isEFaturaRegistered, taxpayer.documentType], [true, true, 'EFatura']);
    await app.getByText('Kayıtlı cari').waitFor();
    await app.getByText('e-Fatura olarak kesilir', { exact: true }).waitFor();
    assert.equal(await app.getByText('e-Arşiv olarak kesilir', { exact: true }).count(), 0);
    await app.locator('#taxId').fill('');
    await app
      .getByRole('button', { name: /Taslak oluştur/ })
      .first()
      .click();
    await app.getByText('Eksik veya hatalı alanlar var.').waitFor();
    await app.locator('#title').fill('Yerel test alıcısı');
    await app.locator('#loc-city').selectOption('İstanbul');
    await app.locator('input[id^="n-"]').first().fill('Test hizmeti');
    await app.locator('input[id^="pr-"]').first().fill('100');
    const draftRequest = app.waitForRequest(
      (r) =>
        new URL(r.url()).pathname === '/v3/api/invoices' &&
        r.method() === 'POST',
    );
    await app
      .getByRole('button', { name: /Taslak oluştur/ })
      .first()
      .click();
    const draft = await draftRequest;
    assert.equal(draft.postDataJSON().customer.regime, 'NotATaxpayer');
    assert.ok(draft.headers()['idempotency-key']);
    assert.equal(draft.postDataJSON().lines[0].unitPrice, 100);
    await app.getByRole('heading', { name: 'Fatura ayrıntısı' }).waitFor();
    const clipboardWrite = app.evaluate(() => {
      Object.defineProperty(navigator, 'clipboard', { configurable: true, value: { writeText: async (url) => { window.__invoiceUrl = url; } } });
    });
    await clipboardWrite;
    await app.getByRole('button', { name: /Bağlantı$/ }).click();
    await app.waitForFunction(() => window.__invoiceUrl?.endsWith('#/invoices/example'));
    await app.getByText('GİB’e iletilmedi', { exact: true }).waitFor();
    assert.equal(await app.getByText(localUuid).count(), 0, 'Taslağın yerel UUID’si ETTN gibi gösterildi');
    await app.getByRole('button', { name: 'Biçimler' }).click();
    await app.getByRole('button', { name: 'HTML Önizle' }).click();
    await app.frameLocator('iframe[title="Fatura"]').getByRole('heading', { name: 'Örnek fatura' }).waitFor();
    await app.keyboard.press('Escape');
    const pdf = app.waitForEvent('download');
    await app.getByRole('group', { name: 'PDF işlemleri' }).getByRole('button', { name: 'İndir' }).click();
    assert.match((await pdf).suggestedFilename(), /\.pdf$/);
    reportsBroken = true;
    await app.reload();
    await app.getByRole('heading', { name: 'Fatura ayrıntısı' }).waitFor();
    await app.getByText('e-Arşiv rapor listesi okunamadı.').waitFor();
    reportsBroken = false;
    console.log('PASS taxpayer lookup, draft, link copy, HTML preview, PDF download and broken report response');
    await app.goto(base + '#/settings/company');
    await app.locator('#c-name').fill('IVORY Test Firması Düzenlendi');
    const save = app.waitForRequest(
      (r) => r.method() === 'POST' && r.url().endsWith('/tenants/current/update'),
    );
    await app.getByRole('button', { name: /Kaydet/ }).click();
    assert.equal((await save).postDataJSON().clearWebsite, true);
    assert.equal((await save).postDataJSON().website, null);
    assert.equal(
      (await save).postDataJSON().name,
      'IVORY Test Firması Düzenlendi',
    );
    await app.goto(base + '#/settings/security');
    await app.getByRole('link', { name: 'IP Erişimi' }).click();
    await app.getByRole('heading', { name: 'IP Erişimi' }).waitFor();
    await app.getByLabel('IP adresi veya CIDR').fill('192.0.2.10');
    await app.getByLabel('Kural', { exact: true }).selectOption('deny');
    await app.getByRole('button', { name: 'Kural ekle' }).click();
    await app.getByRole('cell', { name: '192.0.2.10', exact: true }).waitFor();
    for (const route of ['#/gib-portal', '#/efatura-portal', '#/gib-portal/documents']) {
      await app.goto(base + route);
      await app.getByRole('heading', { name: 'GİB portal bağlantısı kapalı' }).waitFor();
      assert.equal(await app.locator('main a[href="#/gib-portal"], main a[href="#/efatura-portal"]').count(), 0, route + ' kendine dönen bağlantı içeriyor');
    }
    await app.getByRole('link', { name: 'Sistem ayarlarını aç' }).click();
    await app.waitForURL('**/#/settings/system-settings');
    platformAdmin = false;
    await app.goto(base + '#/gib-portal');
    await app.reload();
    await app.getByText(/platform yöneticinize başvurun/).waitFor();
    assert.equal(await app.getByRole('link', { name: 'Sistem ayarlarını aç' }).count(), 0);
    platformAdmin = true;
    portalEnabled = true;
    await app.reload();
    await app.getByRole('heading', { name: 'GİB e-Arşiv Portal', exact: true }).waitFor();
    assert.equal(await app.locator('#env-prod').isDisabled(), true);
    await app.goto(base + '#/efatura-portal');
    await app.getByRole('heading', { name: 'GİB e-Fatura Portal', exact: true }).waitFor();
    assert.equal(await app.locator('#ef-env-prod').isDisabled(), true);
    console.log('PASS company update, IP rule, closed portal guidance and both open portal screens');
    await app.goto(base + '#/settings/invoice');
    await app.getByLabel('Para birimi', { exact: true }).selectOption('EUR');
    assert.equal(
      await app.getByText('EUR', { exact: true }).last().textContent(),
      'EUR',
    );
    const [saveDefaults] = await Promise.all([
      app.waitForRequest(
        (request) =>
          request.method() === 'POST' &&
          request.url().endsWith('/v3/api/settings/update'),
      ),
      app.getByRole('button', { name: 'Kaydet', exact: true }).click(),
    ]);
    assert.equal(saveDefaults.postDataJSON().defaults.currency, 'EUR');
    await app.goto(base + '#/settings/notes');
    await app.getByRole('button', { name: 'Not ekle' }).click();
    await app.getByLabel('Şablon başlığı').fill('Test notu');
    await app.getByLabel('Not metni').fill('Yerel not önizlemesi.');
    await app
      .getByText('Yerel not önizlemesi.', { exact: true })
      .last()
      .waitFor();
    const [saveNotes] = await Promise.all([
      app.waitForRequest(
        (request) =>
          request.method() === 'POST' &&
          request.url().endsWith('/v3/api/settings/update'),
      ),
      app.getByRole('button', { name: 'Kaydet', exact: true }).click(),
    ]);
    assert.equal(saveNotes.postDataJSON().noteTemplates[0].title, 'Test notu');
    console.log('PASS invoice defaults and note template requests');
    await app.goto(base + '#/settings/audit');
    await app.getByRole('button', { name: 'Hash zincirini doğrula' }).click();
    await app.getByText('Bütünlük doğrulandı', { exact: true }).waitFor();
    await app.getByText('Kayıt yok.', { exact: true }).waitFor();
    console.log('PASS audit verification and empty results');
    await app.goto(base + '#/settings/certificate?bolum=devices');
    await app.getByText('Eşleşme bekliyor').waitFor();
    signing.consent = false;
    await app.getByRole('button', { name: /Eşleştir$/ }).click();
    await app.getByText('İstek masaüstünde reddedildi.').waitFor();
    signing.consent = true;
    await app.getByRole('button', { name: /Eşleştir$/ }).click();
    await app.getByRole('cell', { name: 'MUHASEBE' }).waitFor();
    await app.getByText('Çevrimiçi').waitFor();
    await app.getByRole('button', { name: 'PIN ile bağlan' }).click();
    await app.getByRole('button', { name: /Bağlı$/ }).waitFor();
    assert.equal(signing.calls.find(([p]) => p === '/connect-bridge')[1].certificate, certificate.certificateBase64);
    await app.getByRole('button', { name: 'Genel bakış' }).click();
    await app.getByRole('button', { name: "Kamu SM'den denetle" }).click();
    await app.getByText('İptal edilmemiş (OCSP)').waitFor();
    await app.getByText('1234567890 firma ile eşleşiyor').waitFor();
    await app.getByRole('button', { name: 'Bekleyen imzalar' }).click();
    await app.getByLabel('Sayfadaki tüm faturaları seç').check();
    signing.cardPresent = false;
    await app.getByRole('button', { name: 'Seçilenleri imzala (3)' }).click();
    await app.getByRole('button', { name: 'İmzala', exact: true }).click();
    await app.getByText('2 fatura imzalanamadı.').waitFor();
    assert.deepEqual(signing.calls.filter(([p]) => p.endsWith('/cancel-prepare')).map(([p, b]) => [p, b.reason]), [2, 3].map((n) => [`/invoices/inv-${n}/cancel-prepare`, 'Kart veya okuyucu çıkarıldı.']));
    assert.equal(signing.calls.find(([p]) => p === '/invoices/inv-1/complete')[1].deviceId, 'device-1');
    signing.cardPresent = true;
    await app.getByLabel('Sayfadaki tüm faturaları seç').check();
    await app.getByRole('button', { name: 'Seçilenleri imzala (2)' }).click();
    await app.getByRole('button', { name: 'İmzala', exact: true }).click();
    await app.getByText('İmza bekleyen fatura yok.').waitFor();
    await app.getByRole('button', { name: 'Geçmiş ve hatalar' }).click();
    await app.getByText('Sunucu / HSM').waitFor();
    await app.getByRole('button', { name: 'Hatalar', exact: true }).click();
    await app.getByText('Sertifikanın süresi dolmuş.').waitFor();
    await app.getByRole('button', { name: 'İmzalama ayarları' }).click();
    assert.equal(await app.getByLabel('Sunucu veya HSM ile').isDisabled(), true);
    await app.getByText("HSM modülü hsm-2: HSM PIN'i reddedildi.").waitFor();
    await app.getByRole('button', { name: 'Bu firmaya ata' }).click();
    await app.getByRole('button', { name: 'Bağlantıyı ve imzayı dene' }).click();
    await app.getByText('İmza denemesi başarılı.').waitFor();
    await app.getByLabel('Sunucu veya HSM ile').check();
    await app.getByLabel('Ödemesi alınan siparişlerin faturasını kendiliğinden onayla').check();
    await app.getByLabel('Otomatik onay üst sınırı (TL)').fill('2500');
    await app.getByRole('button', { name: 'Ayarları kaydet' }).click();
    await app.getByText('İmzalama ayarları kaydedildi.').waitFor();
    assert.deepEqual([signing.policy.method, signing.policy.autoApprove, signing.policy.autoApproveLimit], ['Server', true, 2500]);
    await app.getByText('Zaman damgası (e-Arşiv raporu)').waitFor();
    if (process.env.IVORY_SHOTS) for (const key of ['overview', 'devices', 'queue', 'settings']) {
      await app.goto(base + `#/settings/certificate?bolum=${key}`);
      await app.waitForTimeout(400);
      await app.screenshot({ path: `${process.env.IVORY_SHOTS}/panel-${key}.png`, fullPage: true });
    }
    console.log('PASS e-signature centre: pairing, bulk signing, card removal, server key and policy');
    updates = { ...updateBase, availability: 'NoPackage', candidateVersion: '7.5.6', candidate: { ...updateCandidate, prerelease: true, packageProblem: 'Kurulabilir paket yok. Yayında tek ve tam bir paket bulunmuyor.' } };
    await app.goto(base + '#/settings/system');
    await app.reload();
    await app.getByText('v7.5.6 yayımlandı, kurulabilir paket yok').waitFor();
    assert.equal(await app.getByRole('button', { name: 'İndir ve doğrula' }).count(), 0);
    updates = { ...updateBase, checkFailed: true, error: { code: 'UPDATE_SOURCE_DNS', message: 'GitHub adresi çözümlenemedi.' } };
    await app.reload();
    await app.getByText('Son başarılı denetimde güncel').waitFor();
    await app.getByText(/GitHub adresi çözümlenemedi/).waitFor();
    updates = { ...updateBase, availability: 'Available', candidateVersion: '7.5.6', candidate: updateCandidate, trustConfigured: false };
    await app.reload();
    await app.getByText(/Yayın anahtarı tanımlı değil/).waitFor();
    assert.equal(await app.getByRole('button', { name: 'İndir ve doğrula' }).count(), 0);
    updates = { ...updates, trustConfigured: true };
    await app.reload();
    await app.getByText('Sürüm notları').click();
    await app.getByText(/<img src=x onerror/).waitFor();
    assert.equal(await app.evaluate(() => window.__xss), undefined);
    await app.getByRole('button', { name: 'Güncellemeleri denetle' }).click();
    await app.getByRole('button', { name: 'İndir ve doğrula' }).click();
    const installNow = app.getByRole('button', { name: 'Şimdi kur' });
    await app.getByText(/veritabanını da günceller/).waitFor();
    const ready = updates;
    updates = { ...ready, helper: { ...ready.helper, databaseProblem: 'Veritabanı hesabında eksik yetki var: BACKUP DATABASE.' } };
    await app.reload();
    await app.getByText(/eksik yetki var: BACKUP DATABASE/).waitFor();
    assert.equal(await installNow.isDisabled(), true);
    updates = ready;
    await app.reload();
    await app.getByText(/veritabanını da günceller/).waitFor();
    await installNow.focus();
    await app.keyboard.press('Enter');
    const dialog = app.getByRole('dialog');
    await dialog.getByText(/değişiklikten önce yedeği alınır/).waitFor();
    await dialog.getByLabel('Mevcut şifreniz').fill('yanlis');
    await app.keyboard.press('Enter');
    await app.getByText('Mevcut şifre hatalı.').waitFor();
    await installNow.click();
    await dialog.getByLabel('Mevcut şifreniz').fill('dogru');
    await app.keyboard.press('Enter');
    await app.getByText('Süren işlemlerin bitmesi bekleniyor').waitFor();
    assert.equal(await installNow.isDisabled(), true);
    assert.deepEqual(updateCalls.map(([name]) => name), ['check', 'stage', 'apply', 'apply']);
    assert.deepEqual(updateCalls[3][1], { releaseId: 756, inWindow: false, password: 'dogru', totpCode: null });
    for (const width of [360, 768, 1440]) {
      await app.setViewportSize({ width, height: 920 });
      assert.equal(await app.evaluate(() => document.documentElement.scrollWidth > innerWidth), false, 'güncelleme kartı ' + width);
    }
    restarting = true;
    await app.getByText('Uygulama yeniden başlıyor').waitFor();
    assert.equal(await app.getByText('Sunucuya ulaşılamadı.').count(), 0, 'Beklenen kesinti hata olarak gösterildi');
    updates = { ...updateBase, installedVersion: '7.5.6', previousVersion: '7.5.5', job: { ...updateJob, phase: 'Succeeded', progress: 100, finished: true } };
    restarting = false;
    await app.getByRole('button', { name: 'Paneli yenile' }).waitFor();
    await app.getByRole('button', { name: 'Önceki sürüme dön' }).waitFor();
    updates = { ...updateBase, job: { ...updateJob, phase: 'RolledBack', progress: 100, finished: true, errorCode: 'UPDATE_NOT_READY', message: 'Yeni sürüm doğrulanamadı. Önceki sürüm geri yüklendi ve doğrulandı.' } };
    await app.reload();
    await app.getByText('Kurulum geri alındı').waitFor();
    await app.getByRole('link', { name: 'Güncelleme ayarları' }).click();
    await app.getByLabel('Kurulum biçimi').selectOption('Automatic');
    await app.getByText(/Veritabanını değiştiren sürümler onayınızı bekler/).waitFor();
    await app.getByLabel('Pazartesi').check();
    await app.getByRole('button', { name: 'Güncelleme ayarını kaydet' }).click();
    await app.getByText('Güncelleme ayarları kaydedildi.').waitFor();
    assert.deepEqual(updateCalls.at(-1), ['settings', { ...updatePolicy, mode: 'Automatic', windowDays: ['Sunday', 'Monday'] }]);
    updates = updateBase;
    console.log('PASS update states, confirmation, restart, rollback notice and policy');
    recentAuth = false;
    await app.goto(base + '#/settings/backup');
    await app.getByRole('button', { name: 'Şimdi Tam Yedek Al' }).click();
    await app.getByRole('dialog').getByLabel('Mevcut şifreniz').fill('yanlis');
    await app.keyboard.press('Enter');
    await app.getByText('Mevcut şifre hatalı.').first().waitFor();
    await app.getByRole('button', { name: 'Şimdi Tam Yedek Al' }).click();
    await app.getByRole('dialog').getByLabel('Mevcut şifreniz').fill('dogru');
    await app.keyboard.press('Enter');
    await app.getByRole('dialog').getByLabel('Yedek parolası').fill('Yedek-Parolasi-2027');
    await app.keyboard.press('Enter');
    await app.getByText(/Yedek alındı: deneme/).waitFor();
    assert.deepEqual(backupCalls, [null, null, null, 'Yedek-Parolasi-2027']);
    await app.goto(base + '#/settings/integrations/example');
    assert.equal(await app.getByLabel('İmza anahtarı', { exact: true }).inputValue(), 'Kayıtlı (gizli)');
    await app.getByTitle('Yeni anahtar üret').click();
    await app.getByRole('dialog').getByRole('button', { name: 'Yeni anahtar üret' }).click();
    await app.getByText(/yeniden gösterilmez/).waitFor();
    assert.equal(await app.getByLabel('İmza anahtarı', { exact: true }).inputValue(), 'gfs_yeni');
    console.log('PASS re-authentication, backup passphrase and one-time signing secret');
    let checks = 0;
    const problems = [];
    for (const route of allRoutes.filter((x) => x !== '/login')) {
      const current = route.replace(':id', 'example');
      try {
        const errorCount = failures.length;
        await app.goto(base + '#' + current);
        await app.reload();
        await app.locator('main h1').first().waitFor({ timeout: 3000 });
        for (const width of [360, 390, 768, 1024, 1280, 1440, 1920]) {
          await app.setViewportSize({ width, height: 920 });
          if (
            await app.evaluate(
              () => document.documentElement.scrollWidth > innerWidth,
            )
          )
            problems.push(current + ' overflow ' + width);
        }
        for (const err of failures.slice(errorCount))
          problems.push(current + ' runtime ' + err);
        checks++;
      } catch (e) {
        problems.push(
          current +
            ' ' +
            e.message.split('\n')[0] +
            ' ' +
            (await app.locator('body').innerText()).slice(0, 160) +
            ' errors=' +
            failures.slice(-2).join(','),
        );
      }
    }
    console.log(
      'Authenticated route smoke checks:',
      checks,
      'of',
      allRoutes.length - 1,
    );
    assert.deepEqual(problems, []);

    const redirects = {
      '/account': '/settings/account',
      '/integration': '/settings/api-keys',
      '/users': '/settings/users',
      '/audit': '/settings/audit',
      '/tenants': '/settings/tenants',
      '/announcements': '/settings/announcements',
      '/unknown': '/',
    };
    for (const [from, to] of Object.entries(redirects)) {
      await app.goto(base + '#' + from);
      await app.waitForURL(base + '#' + to);
    }
    await nav.getByRole('button', { name: 'Hesabım', exact: true }).click();
    await nav.getByRole('button', { name: 'Koyu temaya geç' }).click();
    assert.equal(
      await app.locator('html').getAttribute('data-bs-theme'),
      'dark',
    );
    await app.reload();
    assert.equal(
      await app.locator('html').getAttribute('data-bs-theme'),
      'dark',
    );
    await nav.getByRole('button', { name: 'Hesabım', exact: true }).click();
    await nav.getByRole('button', { name: 'Açık temaya geç' }).click();
    assert.equal(
      await app.locator('html').getAttribute('data-bs-theme'),
      'light',
    );
    console.log('PASS seven redirects and theme persistence');
    await app.setViewportSize({ width: 390, height: 920 });
    authMode = 'restricted';
    await app.goto(base + '#/invoices/new');
    await app.reload();
    await app.getByRole('heading', { name: /403/ }).waitFor();
    authMode = 'mfa';
    await app.reload();
    await app.waitForURL('**/#/settings/account');
    await app.getByRole('button', { name: 'Kurulumu başlat' }).click();
    await app.getByRole('dialog').getByLabel('Mevcut şifreniz').fill('dogru');
    await app.keyboard.press('Enter');
    await app.getByLabel('Doğrulama kodu').fill('123456');
    await app.getByRole('button', { name: 'Etkinleştir' }).click();
    await app.getByRole('dialog').getByText(/AAAA-BBBB-CCCC/).waitFor();
    await app.keyboard.press('Escape');
    await app.getByText(/tekrar giriş yapın/).first().waitFor();
    authMode = 'normal';
    await app.goto(base + '#/settings');
    await app.reload();
    await app.getByRole('button', { name: 'Menüyü aç/kapat' }).click();
    await app.getByRole('button', { name: 'Hesabım', exact: true }).click();
    await app.getByRole('button', { name: 'Çıkış', exact: true }).click();
    await app
      .getByRole('heading', { name: 'Hesabınıza giriş yapın' })
      .waitFor();
    console.log('PASS permission denial, MFA enrollment redirect and logout');
    assert.deepEqual(failures, []);
    assert.deepEqual([...unexpected], [], 'Testte karşılığı olmayan API çağrıları');
  } finally {
    await browser.close();
    server?.close();
  }
})().catch((error) => {
  console.error(error);
  if (unexpected.size) console.error('Testte karşılığı olmayan API çağrıları:', [...unexpected]);
  process.exit(1);
});
