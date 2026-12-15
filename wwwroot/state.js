/**
 * State Management - Centralized application state with reactive updates
 */
export const State = {
    user: null,
    data: {
        vehicles: [],
        modules: [],
        workOrders: [],
        users: [],
        auditEvents: []
    },
    currentView: 'overview',
    needsBootstrap: false,
    listeners: new Set(),

    subscribe(fn) {
        this.listeners.add(fn);
        return () => this.listeners.delete(fn);
    },

    notify() {
        this.listeners.forEach(fn => fn(this));
    },

    setUser(user) {
        this.user = user;
        this.notify();
    },

    setData(data) {
        this.data = { ...this.data, ...data };
        this.notify();
    },

    setView(view) {
        this.currentView = view;
        this.notify();
    },

    setBootstrapNeeded(needed) {
        this.needsBootstrap = needed;
        this.notify();
    },

    // Helper getters
    get vehicles() { return this.data.vehicles || []; },
    get modules() { return this.data.modules || []; },
    get workOrders() { return this.data.workOrders || []; },
    get users() { return this.data.users || []; },
    get auditEvents() { return this.data.auditEvents || []; },

    canManageRecords() {
        return this.user && ['administrator', 'technician'].includes(this.user.role);
    },

    canReview() {
        return this.user && ['administrator', 'reviewer'].includes(this.user.role);
    },

    isAdmin() {
        return this.user && this.user.role === 'administrator';
    },

    vehicleById(id) {
        return this.vehicles.find(v => v.id === id);
    },

    moduleById(id) {
        return this.modules.find(m => m.id === id);
    },

    workOrderById(id) {
        return this.workOrders.find(w => w.id === id);
    }
};