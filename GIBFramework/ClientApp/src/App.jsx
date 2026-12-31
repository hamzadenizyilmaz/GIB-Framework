import { lazy, Suspense, useEffect, useRef } from 'react';
import { Link, Navigate, Route, Routes, useLocation, useNavigate } from 'react-router';
import { api, MFA_REQUIRED_EVENT, PASSWORD_CHANGE_EVENT, setReauthentication } from './api.js';
import { AnnouncementPopup } from './components/AnnouncementPopup.jsx';
import { Install } from './pages/Install.jsx';
import { Layout } from './components/Layout.jsx';
import { ErrorAlert, Spinner, useDialogs, useToast } from './components/ui.jsx';
import { useSession } from './session.jsx';
import { Account, ChangePassword, Login } from './pages/Auth.jsx';
import { Dashboard } from './pages/Dashboard.jsx';
import { InvoiceList } from './pages/InvoiceList.jsx';
import { InvoiceDetail } from './pages/InvoiceDetail.jsx';
import { InvoiceForm } from './pages/InvoiceForm.jsx';
import { EArchiveReports } from './pages/EArchiveReports.jsx';
import { Incoming } from './pages/Incoming.jsx';
import { GibPortal, EFaturaPortal } from './pages/GibPortal.jsx';
import { Compliance } from './pages/Compliance.jsx';
import { TaxOffices } from './pages/TaxOffices.jsx';
import { Audit } from './pages/Audit.jsx';
import { Tenants } from './pages/Tenants.jsx';
import { Announcements } from './pages/Announcements.jsx';
import { Customers } from './pages/Customers.jsx';
import { Products } from './pages/Products.jsx';
import { SettingsHub, SettingsShell } from './pages/settings/SettingsLayout.jsx';
import { IpAccessSettings, OutboundNetworkSettings, SecuritySettings } from './pages/settings/SecuritySettings.jsx';
import { AppearanceSettings } from './pages/settings/AppearanceSettings.jsx';
import { CertificateSettings, SystemSettings } from './pages/settings/SystemSettings.jsx';
import { ESignPage } from './pages/settings/ESignPage.jsx';
import { PlatformSystemSettings } from './pages/settings/PlatformSystemSettings.jsx';
import { CompanySettings } from './pages/settings/CompanySettings.jsx';
import { BankAccountSettings, InvoiceDefaultsSettings, NoteTemplateSettings, NumberingSettings } from './pages/settings/InvoiceSettings.jsx';
import { RolesSettings, UsersSettings } from './pages/settings/TeamSettings.jsx';
import { ApiKeySettings } from './pages/settings/ApiKeySettings.jsx';
import { LocationSettings } from './pages/settings/LocationSettings.jsx';
import { GibDocuments } from './pages/GibDocuments.jsx';
import { PortalClosed } from './pages/PortalClosed.jsx';

const MFA_PAGE = '/settings/account';
const ACTIVITY_EVENTS = ['mousedown', 'keydown', 'touchstart', 'wheel'];
const Developers = lazy(() => import('./pages/Developers.jsx').then((module) => ({ default: module.Developers })));
const EmailSettings = lazy(() => import('./pages/settings/MessagingSettings.jsx').then((module) => ({ default: module.EmailSettings })));
const SmsSettings = lazy(() => import('./pages/settings/MessagingSettings.jsx').then((module) => ({ default: module.SmsSettings })));
const TemplateSettings = lazy(() => import('./pages/settings/MessagingSettings.jsx').then((module) => ({ default: module.TemplateSettings })));
const MessageLogSettings = lazy(() => import('./pages/settings/MessagingSettings.jsx').then((module) => ({ default: module.MessageLogSettings })));
const IntegrationSettings = lazy(() => import('./pages/settings/IntegrationSettings.jsx').then((module) => ({ default: module.IntegrationSettings })));
const IntegrationDetailSettings = lazy(() => import('./pages/settings/IntegrationSettings.jsx').then((module) => ({ default: module.IntegrationDetailSettings })));
const Cargo = lazy(() => import('./pages/Cargo.jsx').then((module) => ({ default: module.Cargo })));
const ShipmentDetail = lazy(() => import('./pages/ShipmentDetail.jsx').then((module) => ({ default: module.ShipmentDetail })));
const ReturnCodeDetail = lazy(() => import('./pages/ReturnCodeDetail.jsx').then((module) => ({ default: module.ReturnCodeDetail })));
const CustomerDetail = lazy(() => import('./pages/CustomerDetail.jsx').then((module) => ({ default: module.CustomerDetail })));
const ProductDetail = lazy(() => import('./pages/ProductDetail.jsx').then((module) => ({ default: module.ProductDetail })));
const Orders = lazy(() => import('./pages/Orders.jsx').then((module) => ({ default: module.Orders })));
const OrderDetail = lazy(() => import('./pages/OrderDetail.jsx').then((module) => ({ default: module.OrderDetail })));
const Reports = lazy(() => import('./pages/Reports.jsx').then((module) => ({ default: module.Reports })));
const DocumentsHub = lazy(() => import('./pages/DocumentsHub.jsx').then((module) => ({ default: module.DocumentsHub })));
const BackupSettings = lazy(() => import('./pages/settings/BackupSettings.jsx').then((module) => ({ default: module.BackupSettings })));
const SecurityShieldSettings = lazy(() => import('./pages/settings/SecurityShieldSettings.jsx').then((module) => ({ default: module.SecurityShieldSettings })));
const ProviderProfilesSettings = lazy(() => import('./pages/settings/ProviderProfilesSettings.jsx').then((module) => ({ default: module.ProviderProfilesSettings })));

function useIdleLogout() {
  const session = useSession();
  const navigate = useNavigate();
  const toast = useToast();
  const minutes = session.permissions?.idleLogoutMinutes || 0;
  useEffect(() => {
    if (!minutes) return undefined;
    let timer;
    const expire = async () => {
      try {
        await session.logout();
        toast('Hareketsizlik nedeniyle oturum kapatıldı.', 'info');
        navigate('/login');
      } catch (error) {
        toast.error(error);
        timer = setTimeout(expire, 30000);
      }
    };
    const reset = () => {
      clearTimeout(timer);
      timer = setTimeout(expire, minutes * 60000);
    };
    reset();
    ACTIVITY_EVENTS.forEach((e) => window.addEventListener(e, reset, { passive: true }));
    return () => {
      clearTimeout(timer);
      ACTIVITY_EVENTS.forEach((e) => window.removeEventListener(e, reset));
    };
  }, [minutes, session.logout, navigate, toast]);
}

function useReauthentication() {
  const dialogs = useDialogs();
  const pending = useRef(null);
  useEffect(() => {
    const prompt = async () => {
      const form = await dialogs.form({
        title: 'Kimliğinizi doğrulayın', submitText: 'Doğrula',
        body: <p>Bu işlem için şifrenizi yeniden girin.</p>,
        fields: [
          { name: 'password', label: 'Mevcut şifreniz', type: 'password', required: true, autocomplete: 'current-password' },
          { name: 'totpCode', label: 'Doğrulama veya kurtarma kodu (iki adımlı doğrulama açıksa)', autocomplete: 'one-time-code' },
        ],
      });
      if (!form) return false;
      await api.post('/v3/api/auth/reauthenticate', { password: form.password, totpCode: form.totpCode?.trim() || null });
      return true;
    };
    setReauthentication(() => {
      pending.current ??= prompt().finally(() => { pending.current = null; });
      return pending.current;
    });
    return () => setReauthentication(null);
  }, [dialogs.form]);
}

function InSettings({ children }) {
  return <SettingsShell>{children}</SettingsShell>;
}

function Guard({ policy, children }) {
  const session = useSession();
  const location = useLocation();
  if (!session.permissions) return <Navigate to="/login" replace state={{ from: location.pathname }} />;
  if (session.permissions.mustChangePassword && location.pathname !== '/change-password') return <Navigate to="/change-password" replace />;
  if (session.permissions.mfaRequired && !session.permissions.mustChangePassword && location.pathname !== MFA_PAGE) return <Navigate to={MFA_PAGE} replace />;
  if (policy && !session.can(policy)) {
    return <Layout><div role="alert" className="alert alert-warning">
      <h1 className="h5">403 · Erişim reddedildi</h1>
      <p>Bu sayfayı açmak için gerekli yetkiniz yok.</p>
      <Link className="btn btn-outline-secondary" to="/">Ana sayfaya dön</Link>
    </div></Layout>;
  }
  return <Layout><Suspense fallback={<Spinner />}>{children}</Suspense></Layout>;
}

function PortalGate({ children }) {
  return useSession().permissions.portalEnabled ? children : <PortalClosed />;
}

export default function App() {
  const toast = useToast();
  const session = useSession();
  const navigate = useNavigate();
  const location = useLocation();
  const from = location.state?.from;
  const afterLogin = typeof from === 'string' && /^\/(?!\/)/.test(from) ? from : '/';

  useIdleLogout();
  useReauthentication();

  useEffect(() => {
    const onChange = () => navigate('/change-password');
    const onMfa = () => session.reload().then(() => navigate(MFA_PAGE));
    window.addEventListener(PASSWORD_CHANGE_EVENT, onChange);
    window.addEventListener(MFA_REQUIRED_EVENT, onMfa);
    return () => {
      window.removeEventListener(PASSWORD_CHANGE_EVENT, onChange);
      window.removeEventListener(MFA_REQUIRED_EVENT, onMfa);
    };
  }, [navigate, session.reload]);

  if (location.pathname === '/install') return <Install />;

  if (session.loading) {
    return <div className="d-flex justify-content-center align-items-center min-vh-100"><Spinner /></div>;
  }

  if (session.error) {
    return <main className="container py-5">
      <h1 className="h4">Oturum bilgileri yüklenemedi</h1>
      <ErrorAlert error={session.error} />
      <button className="btn btn-primary me-2" onClick={session.reload}>Tekrar dene</button>
      {session.tenantOverride && <button className="btn btn-outline-secondary me-2" onClick={() => session.selectTenant(null)}>Firma seçimini kaldır</button>}
      <button className="btn btn-outline-secondary" onClick={() => session.logout().catch(toast.error)}>Oturumu kapat</button>
    </main>;
  }

  return (
    <>
      <Routes>
        <Route path="/login" element={session.permissions ? <Navigate to={afterLogin} replace /> : <Login />} />
        <Route path="/change-password" element={<Guard><ChangePassword /></Guard>} />
        <Route path="/account" element={<Navigate to="/settings/account" replace />} />
        <Route path="/" element={<Guard><Dashboard /></Guard>} />
        <Route path="/invoices" element={<Guard policy="InvoiceRead"><InvoiceList /></Guard>} />
        <Route path="/invoices/new" element={<Guard policy="InvoiceCreate"><InvoiceForm /></Guard>} />
        <Route path="/invoices/:id/edit" element={<Guard policy="InvoiceCreate"><InvoiceForm /></Guard>} />
        <Route path="/invoices/:id" element={<Guard policy="InvoiceRead"><InvoiceDetail /></Guard>} />
        <Route path="/earsiv-reports" element={<Guard policy="InvoiceRead"><EArchiveReports /></Guard>} />
        <Route path="/incoming" element={<Guard policy="IncomingManage"><Incoming /></Guard>} />
        <Route path="/efatura-portal" element={<Guard policy="GibPortal"><PortalGate><EFaturaPortal /></PortalGate></Guard>} />
        <Route path="/gib-portal" element={<Guard policy="GibPortal"><PortalGate><GibPortal /></PortalGate></Guard>} />
        <Route path="/gib-portal/documents" element={<Guard policy="GibPortal"><PortalGate><GibDocuments /></PortalGate></Guard>} />
        <Route path="/esign" element={<Guard><ESignPage /></Guard>} />
        <Route path="/customers" element={<Guard policy="InvoiceRead"><Customers /></Guard>} />
        <Route path="/customers/:id" element={<Guard policy="InvoiceRead"><CustomerDetail /></Guard>} />
        <Route path="/products" element={<Guard policy="InvoiceRead"><Products /></Guard>} />
        <Route path="/products/:id" element={<Guard policy="InvoiceRead"><ProductDetail /></Guard>} />
        <Route path="/orders" element={<Guard policy="OrderRead"><Orders /></Guard>} />
        <Route path="/orders/:id" element={<Guard policy="OrderRead"><OrderDetail /></Guard>} />
        <Route path="/cargo" element={<Guard policy="CargoRead"><Cargo /></Guard>} />
        <Route path="/cargo/shipments/:id" element={<Guard policy="CargoRead"><ShipmentDetail /></Guard>} />
        <Route path="/shipping/shipments/:id" element={<Guard policy="CargoRead"><ShipmentDetail /></Guard>} />
        <Route path="/cargo/returns/:id" element={<Guard policy="CargoRead"><ReturnCodeDetail /></Guard>} />
        <Route path="/reports" element={<Guard policy="ReportRead"><Reports /></Guard>} />
        <Route path="/documents" element={<Guard policy="InvoiceRead"><DocumentsHub /></Guard>} />
        <Route path="/settings" element={<Guard><SettingsHub /></Guard>} />
        <Route path="/settings/company" element={<Guard policy="InvoiceRead"><CompanySettings /></Guard>} />
        <Route path="/settings/invoice" element={<Guard policy="InvoiceRead"><InvoiceDefaultsSettings /></Guard>} />
        <Route path="/settings/notes" element={<Guard policy="InvoiceRead"><NoteTemplateSettings /></Guard>} />
        <Route path="/settings/banks" element={<Guard policy="InvoiceRead"><BankAccountSettings /></Guard>} />
        <Route path="/settings/numbering" element={<Guard policy="InvoiceRead"><NumberingSettings /></Guard>} />
        <Route path="/settings/users" element={<Guard policy="UserManage"><UsersSettings /></Guard>} />
        <Route path="/settings/roles" element={<Guard><RolesSettings /></Guard>} />
        <Route path="/settings/api-keys" element={<Guard policy="ApiKeyManage"><ApiKeySettings /></Guard>} />
        <Route path="/settings/locations" element={<Guard><LocationSettings /></Guard>} />
        <Route path="/settings/account" element={<Guard><InSettings><Account /></InSettings></Guard>} />
        <Route path="/settings/security" element={<Guard policy="SecurityManage"><SecuritySettings /></Guard>} />
        <Route path="/settings/security/shield" element={<Guard policy="PlatformAdmin"><SecurityShieldSettings /></Guard>} />
        <Route path="/settings/security/ip-access" element={<Guard policy="IpAccessManage"><IpAccessSettings /></Guard>} />
        <Route path="/settings/security/outbound-network" element={<Guard policy="PlatformAdmin"><OutboundNetworkSettings /></Guard>} />
        <Route path="/settings/backup" element={<Guard policy="BackupManage"><BackupSettings /></Guard>} />
        <Route path="/settings/certificate" element={<Guard><ESignPage /></Guard>} />
        <Route path="/settings/certificate/summary" element={<Guard><CertificateSettings /></Guard>} />
        <Route path="/settings/appearance" element={<Guard><AppearanceSettings /></Guard>} />
        <Route path="/settings/system" element={<Guard policy="SystemRead"><SystemSettings /></Guard>} />
        <Route path="/settings/system-settings" element={<Guard policy="PlatformAdmin"><PlatformSystemSettings /></Guard>} />
        <Route path="/settings/email" element={<Guard policy="MessagingManage"><EmailSettings /></Guard>} />
        <Route path="/settings/sms" element={<Guard policy="MessagingManage"><SmsSettings /></Guard>} />
        <Route path="/settings/templates" element={<Guard policy="MessagingManage"><TemplateSettings /></Guard>} />
        <Route path="/settings/messages" element={<Guard policy="MessagingManage"><MessageLogSettings /></Guard>} />
        <Route path="/settings/integrations" element={<Guard policy="IntegrationManage"><IntegrationSettings /></Guard>} />
        <Route path="/settings/integrations/:id" element={<Guard policy="IntegrationManage"><IntegrationDetailSettings /></Guard>} />
        <Route path="/settings/gib-connections" element={<Guard policy="IntegrationManage"><ProviderProfilesSettings /></Guard>} />
        <Route path="/settings/provider-profiles" element={<Guard policy="IntegrationManage"><ProviderProfilesSettings /></Guard>} />
        <Route path="/settings/audit" element={<Guard policy="AuditRead"><InSettings><Audit /></InSettings></Guard>} />
        <Route path="/settings/tax-offices" element={<Guard><InSettings><TaxOffices /></InSettings></Guard>} />
        <Route path="/settings/gib-portal" element={<Guard policy="GibPortal"><InSettings><PortalGate><GibPortal /></PortalGate></InSettings></Guard>} />
        <Route path="/settings/developers" element={<Guard><InSettings><Developers /></InSettings></Guard>} />
        <Route path="/settings/tenants" element={<Guard policy="PlatformAdmin"><InSettings><Tenants /></InSettings></Guard>} />
        <Route path="/settings/announcements" element={<Guard policy="PlatformAdmin"><InSettings><Announcements /></InSettings></Guard>} />
        <Route path="/developers" element={<Guard><Developers /></Guard>} />
        <Route path="/integration" element={<Navigate to="/settings/api-keys" replace />} />
        <Route path="/users" element={<Navigate to="/settings/users" replace />} />
        <Route path="/compliance" element={<Guard><Compliance /></Guard>} />
        <Route path="/tax-offices" element={<Guard><TaxOffices /></Guard>} />
        <Route path="/audit" element={<Navigate to="/settings/audit" replace />} />
        <Route path="/tenants" element={<Navigate to="/settings/tenants" replace />} />
        <Route path="/announcements" element={<Navigate to="/settings/announcements" replace />} />
        <Route path="*" element={<Navigate to="/" replace />} />
      </Routes>
      {session.permissions && !session.permissions.mustChangePassword && !session.permissions.mfaRequired
        && <AnnouncementPopup trigger={session.permissions.userId} />}
    </>
  );
}
