/**
 * Tufix CP Desk — Ultra Modern Application Entry Point
 * ES module wiring: api, state, ui, navigation, components
 * Adds: PWA service worker, SignalR real-time hub, command palette
 */
import { API } from './api.js';
import { State } from './state.js';
import { UI } from './ui.js';
import { Navigation } from './navigation.js';
import { Components } from './components.js';
import { I18n } from './i18n.js';

let hubConnection = null;

const App = {
    // Delegate State accessors for components/navigation
    get user() { return State.user; },
    get data() { return State.data; },
    get currentView() { return State.currentView; },
    get vehicles() { return State.vehicles; },
    get modules() { return State.modules; },
    get workOrders() { return State.workOrders; },
    get users() { return State.users; },
    get auditEvents() { return State.auditEvents; },

    canManageRecords() { return State.canManageRecords(); },
    canReview() { return State.canReview(); },
    isAdmin() { return State.isAdmin(); },
    vehicleById(id) { return State.vehicleById(id); },
    moduleById(id) { return State.moduleById(id); },
    workOrderById(id) { return State.workOrderById(id); },
    usernameById(id) {
        const u = State.users.find(x => x.id === id);
        return u ? u.username : null;
    },

    async init() {
        Components.init(this);
        I18n.init();
        this.renderLanguageSelector();

        // Register PWA service worker
        if ('serviceWorker' in navigator) {
            try {
                const registration = await navigator.serviceWorker.register('/sw.js');
                console.log('[PWA] Service Worker registered:', registration.scope);
            } catch (err) {
                console.warn('[PWA] Service Worker registration failed:', err);
            }
        }

        try {
            const setupStatus = await API.get('/api/auth/setup-status');
            State.setBootstrapNeeded(setupStatus.needsAdministrator);

            if (setupStatus.needsAdministrator) {
                this.showLoginScreen();
                return;
            }

            // Try to restore session
            const stateResponse = await API.get('/api/state');
            State.setUser(stateResponse.currentUser);
            State.setData({
                vehicles: stateResponse.vehicles || [],
                modules: stateResponse.modules || [],
                workOrders: stateResponse.workOrders || [],
                users: stateResponse.users || [],
                auditEvents: stateResponse.auditEvents || []
            });
            this.showMainApp();

            // Connect SignalR hub for real-time work order updates
            this.connectSignalR();
        } catch (error) {
            if (error.status === 401) {
                this.showLoginScreen();
            } else {
                UI.showToast('Failed to initialize application', 'error');
                this.showLoginScreen();
            }
        }
    },

    // ------------------------------------------------------------------
    // SignalR real-time hub
    // ------------------------------------------------------------------
    async connectSignalR() {
        try {
            const { signalR } = await import('@microsoft/signalr');
            const baseUrl = window.location.origin;
            hubConnection = new signalR.HubConnectionBuilder()
                .withUrl(`${baseUrl}/hub/tufix`, {
                    skipNegotiation: true,
                    transport: signalR.HttpTransportType.WebSockets,
                })
                .withAutomaticReconnect()
                .build();

            hubConnection.on('workOrderChanged', (data) => {
                console.log('[SignalR] workOrderChanged:', data);
                UI.showToast(`Work order ${data.workOrderId} updated`, 'info');
                this.refreshData();
            });

            hubConnection.on('workOrderListChanged', (data) => {
                console.log('[SignalR] workOrderListChanged:', data);
                UI.showToast('Work order list updated', 'info');
                this.refreshData();
            });

            await hubConnection.start();
            console.log('[SignalR] Connected');
        } catch (err) {
            // SignalR is optional; the app works without real-time updates
            console.warn('[SignalR] Connection failed (non-fatal):', err.message);
        }
    },

    async disconnectSignalR() {
        if (hubConnection) {
            await hubConnection.stop();
            hubConnection = null;
        }
    },

    // ------------------------------------------------------------------
    showLoginScreen() {
        document.getElementById('login-screen').style.display = 'flex';
        document.getElementById('app-shell').hidden = true;

        const bootstrapForm = document.getElementById('bootstrap-form');
        const loginForm = document.getElementById('login-form');

        if (State.needsBootstrap) {
            bootstrapForm.hidden = false;
            loginForm.hidden = true;
            this.setupBootstrapForm();
        } else {
            bootstrapForm.hidden = true;
            loginForm.hidden = false;
            this.setupLoginForm();
        }
    },

    setupBootstrapForm() {
        const form = document.getElementById('bootstrap-form');
        if (form.dataset.bound) return;
        form.dataset.bound = 'true';

        form.addEventListener('submit', async (e) => {
            e.preventDefault();
            const errorEl = document.getElementById('bootstrap-error');
            errorEl.textContent = '';

            try {
                const result = await API.post('/api/auth/bootstrap', {
                    setupCode: document.getElementById('setup-code').value.trim(),
                    username: document.getElementById('setup-username').value.trim(),
                    password: document.getElementById('setup-password').value
                });
                State.setUser(result.user);
                State.setBootstrapNeeded(false);
                await this.refreshData();
                this.showMainApp();
                UI.showToast('Administrator account created successfully', 'success');
            } catch (error) {
                errorEl.textContent = error.message || 'Failed to create administrator account';
            }
        });
    },

    setupLoginForm() {
        const form = document.getElementById('login-form');
        if (form.dataset.bound) return;
        form.dataset.bound = 'true';

        form.addEventListener('submit', async (e) => {
            e.preventDefault();
            const errorEl = document.getElementById('login-error');
            errorEl.textContent = '';

            try {
                const result = await API.post('/api/auth/login', {
                    username: document.getElementById('login-username').value.trim(),
                    password: document.getElementById('login-password').value
                });
                State.setUser(result.user);
                await this.refreshData();
                this.showMainApp();
                UI.showToast(`Welcome back, ${result.user.username}`, 'success');
            } catch (error) {
                errorEl.textContent = error.message || 'Invalid username or password';
            }
        });
    },

    showMainApp() {
        document.getElementById('login-screen').style.display = 'none';
        document.getElementById('app-shell').hidden = false;

        const user = State.user;
        document.getElementById('current-user').textContent = `${user.username} · ${user.role}`;

        Navigation.init(this);
        this.renderCurrentView();
    },

    renderLanguageSelector() {
        const select = document.getElementById('language-select');
        if (!select) return;
        select.innerHTML = I18n.languageOptions();
        select.onchange = (e) => {
            I18n.set(e.target.value);
            this.refreshTranslations();
            this.renderCurrentView();
        };
    },

    refreshTranslations() {
        document.querySelectorAll('[data-i18n]').forEach(el => {
            const key = el.getAttribute('data-i18n');
            el.textContent = I18n.t(key);
        });
        document.querySelectorAll('[data-i18n-placeholder]').forEach(el => {
            const key = el.getAttribute('data-i18n-placeholder');
            el.placeholder = I18n.t(key);
        });
        document.querySelectorAll('[data-i18n-title]').forEach(el => {
            const key = el.getAttribute('data-i18n-title');
            el.title = I18n.t(key);
        });
        const titles = {
            dashboard: 'pageTitleDashboard',
            overview: 'pageTitleDashboard',
            vehicles: 'pageTitleVehicles',
            modules: 'pageTitleModules',
            'work-orders': 'pageTitleWorkOrders',
            ownership: 'pageTitleOwnership',
            team: 'pageTitleTeam',
            referrals: 'pageTitleReferrals',
            simulator: 'pageTitleSimulator',
            audit: 'pageTitleAudit',
            safety: 'pageTitleSafety'
        };
        const view = State.currentView;
        if (titles[view]) {
            document.getElementById('page-title').textContent = I18n.t(titles[view]);
        }
        this.renderLanguageSelector();
    },

    renderCurrentView() {
        const main = document.getElementById('view-container');
        const view = State.currentView;
        const user = State.user;

        if (view === 'team' && !this.isAdmin()) {
            State.setView('dashboard');
            return;
        }

        const titles = {
            dashboard: 'pageTitleDashboard',
            overview: 'pageTitleDashboard',
            vehicles: 'pageTitleVehicles',
            modules: 'pageTitleModules',
            'work-orders': 'pageTitleWorkOrders',
            ownership: 'pageTitleOwnership',
            team: 'pageTitleTeam',
            referrals: 'pageTitleReferrals',
            simulator: 'pageTitleSimulator',
            audit: 'pageTitleAudit',
            safety: 'pageTitleSafety'
        };
        document.getElementById('page-title').textContent = I18n.t(titles[view] || 'pageTitleDashboard', 'Overview');

        switch (view) {
            case 'dashboard':
            case 'overview':
                main.innerHTML = Components.renderOverview(this);
                break;
            case 'vehicles':
                main.innerHTML = Components.renderVehicles(this);
                break;
            case 'modules':
                main.innerHTML = Components.renderModules(this);
                break;
            case 'work-orders':
                main.innerHTML = Components.renderWorkOrders(this);
                break;
            case 'ownership':
                main.innerHTML = Components.renderOwnership(this);
                break;
            case 'team':
                main.innerHTML = Components.renderTeam(this);
                break;
            case 'referrals':
                main.innerHTML = Components.renderReferrals(this);
                break;
            case 'simulator':
                main.innerHTML = Components.renderSimulator(this);
                break;
            case 'audit':
                main.innerHTML = Components.renderAudit(this);
                break;
            case 'safety':
                main.innerHTML = Components.renderSafety(this);
                break;
            default:
                main.innerHTML = Components.renderOverview(this);
        }

        Components.initEventHandlers(this, view);
        Navigation.updateCreateButton();

        document.querySelectorAll('#navigation .nav-item[data-view]').forEach(btn => {
            const isActive = btn.dataset.view === view;
            btn.classList.toggle('active', isActive);
            if (isActive) btn.setAttribute('aria-current', 'true');
            else btn.removeAttribute('aria-current');
        });
    },

    navigate(view) {
        State.setView(view);
        this.renderCurrentView();
        window.scrollTo(0, 0);
    },

    async refreshData() {
        try {
            const stateResponse = await API.get('/api/state');
            State.setUser(stateResponse.currentUser);
            State.setData({
                vehicles: stateResponse.vehicles || [],
                modules: stateResponse.modules || [],
                workOrders: stateResponse.workOrders || [],
                users: stateResponse.users || [],
                auditEvents: stateResponse.auditEvents || []
            });
            if (!document.getElementById('app-shell').hidden) {
                this.renderCurrentView();
            }
        } catch (error) {
            console.error('Failed to refresh data:', error);
            UI.showToast('Failed to refresh data', 'error');
        }
    },

    async handleLogout() {
        try {
            await API.post('/api/auth/logout');
            await this.disconnectSignalR();
            State.setUser(null);
            State.setData({ vehicles: [], modules: [], workOrders: [], users: [], auditEvents: [] });
            State.setView('dashboard');
            this.showLoginScreen();
            UI.showToast('Signed out successfully', 'info');
        } catch (error) {
            UI.showToast('Failed to sign out', 'error');
        }
    },

    showChangePasswordModal() {
        const html = `
            <form id="change-password-form" class="modal-form">
                ${UI.createField('Current password', 'currentPassword', { type: 'password', fullWidth: true })}
                ${UI.createField('New password', 'newPassword', { type: 'password', min: '14', max: '128', hint: 'Use a unique passphrase with at least 14 characters.', fullWidth: true })}
                ${UI.createField('Confirm new password', 'confirmPassword', { type: 'password', fullWidth: true })}
            </form>`;

        UI.showModal('Change Your Password', html, [
            { text: 'Cancel', class: 'btn-secondary', action: 'close' },
            { text: 'Change password', class: 'btn-primary', action: async () => {
                const form = document.getElementById('change-password-form');
                if (!form.reportValidity()) return false;
                const data = UI.getFormData(form);
                if (data.newPassword !== data.confirmPassword) {
                    UI.showToast('New passwords do not match', 'error');
                    return false;
                }
                try {
                    await API.post('/api/auth/password', {
                        currentPassword: data.currentPassword,
                        newPassword: data.newPassword
                    });
                    UI.closeModal();
                    UI.showToast('Password changed. Please sign in with your new password.', 'success');
                    setTimeout(() => this.handleLogout(), 1500);
                } catch (error) {
                    UI.showToast(error.message || 'Failed to change password', 'error');
                    return false;
                }
            }}
        ]);
    }
};

// Boot
document.addEventListener('DOMContentLoaded', () => {
    App.init();
});

// Expose App globally for inline event handlers in components
window.__TufixApp = App;
