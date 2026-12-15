/**
 * Navigation - Handles view routing and sidebar navigation
 */
export const Navigation = {
    app: null,
    views: [
        { id: 'overview', label: 'Overview', icon: '◫', roles: ['administrator', 'technician', 'reviewer'] },
        { id: 'vehicles', label: 'Vehicles', icon: '▣', roles: ['administrator', 'technician'] },
        { id: 'modules', label: 'Modules', icon: '▤', roles: ['administrator', 'technician'] },
        { id: 'work-orders', label: 'Work orders', icon: '☷', roles: ['administrator', 'technician', 'reviewer'] },
        { id: 'ownership', label: 'Ownership review', icon: '✓', roles: ['administrator', 'reviewer'] },
        { id: 'team', label: 'Team accounts', icon: '♙', roles: ['administrator'] },
        { id: 'referrals', label: 'Provider referrals', icon: '↗', roles: ['administrator', 'technician', 'reviewer'] },
        { id: 'simulator', label: 'Handshake simulator', icon: '⌁', roles: ['administrator', 'technician'] },
        { id: 'audit', label: 'Audit trail', icon: '◷', roles: ['administrator', 'reviewer'] }
    ],

    init(app) {
        this.app = app;
        this.bindEvents();
        this.updateNavVisibility();
    },

    bindEvents() {
        // Sidebar navigation
        document.querySelectorAll('#navigation .nav-item').forEach(btn => {
            btn.addEventListener('click', () => {
                const view = btn.dataset.view;
                if (view && !btn.hidden) {
                    this.app.navigate(view);
                }
            });
        });

        // Brand click
        document.querySelector('.brand').addEventListener('click', (e) => {
            e.preventDefault();
            this.app.navigate('dashboard');
        });

        // Create button
        document.getElementById('create-button').addEventListener('click', () => {
            this.handleCreateClick();
        });

        // Change password button
        document.getElementById('change-password-button').addEventListener('click', () => {
            this.app.showChangePasswordModal();
        });

        // Logout
        document.getElementById('logout-button').addEventListener('click', () => {
            this.app.handleLogout();
        });
    },

    updateNavVisibility() {
        if (!this.app.user) return;

        const userRole = this.app.user.role;
        const navItems = document.querySelectorAll('#navigation .nav-item[data-view]');

        navItems.forEach(item => {
            const viewId = item.dataset.view;
            const view = this.views.find(v => v.id === viewId);
            if (view) {
                item.hidden = !view.roles.includes(userRole);
            }
        });

        // Update create button visibility and label
        this.updateCreateButton();
    },

    updateCreateButton() {
        const createBtn = document.getElementById('create-button');
        const createSpan = createBtn.querySelector('span');
        const view = this.app.currentView;

        if (!this.app.canManageRecords() && view !== 'team') {
            createBtn.hidden = true;
            return;
        }

        const labels = {
            vehicles: 'New vehicle',
            modules: 'New module',
            'work-orders': 'New work order',
            team: 'New account',
            ownership: 'Submit evidence',
            referrals: 'Record referral'
        };

        if (labels[view]) {
            createBtn.hidden = false;
            createSpan.textContent = labels[view];
        } else {
            createBtn.hidden = true;
        }
    },

    handleCreateClick() {
        const view = this.app.currentView;

        switch (view) {
            case 'vehicles':
                this.showCreateVehicleDialog();
                break;
            case 'modules':
                this.showCreateModuleDialog();
                break;
            case 'work-orders':
                this.showCreateWorkOrderDialog();
                break;
            case 'team':
                this.showCreateUserDialog();
                break;
            case 'ownership':
                // This is handled per work order, not a global create
                UI.showToast('Submit ownership evidence from a work order in "Ownership Review" status', 'info');
                break;
            case 'referrals':
                UI.showToast('Record a referral from a work order in "Approved for Referral" status', 'info');
                break;
        }
    },

    // Dialog helpers
    showCreateVehicleDialog() {
        const html = `
            <form id="create-vehicle-form" class="modal-form">
                ${UI.createField('Display label', 'label', { hint: 'A shop reference; do not include customer names.', fullWidth: true })}
                ${UI.createField('VIN suffix', 'vinSuffix', { hint: 'Final four characters only (letters/numbers, no I, O, Q).', placeholder: 'A1B2', fullWidth: true })}
                ${UI.createField('Make', 'make', { fullWidth: true })}
                ${UI.createField('Model', 'model', { fullWidth: true })}
                ${UI.createField('Model year', 'year', { type: 'number', min: '1950', max: String(new Date().getFullYear() + 2), fullWidth: true })}
            </form>
        `;

        UI.showModal('Add Vehicle', html, [
            { text: 'Cancel', class: 'btn-secondary', action: 'close' },
            { text: 'Create Vehicle', class: 'btn-primary', action: async () => await this.handleCreateVehicle() }
        ]);
    },

    async handleCreateVehicle() {
        const form = document.getElementById('create-vehicle-form');
        if (!form.reportValidity()) return false;

        const data = UI.getFormData(form);
        data.year = parseInt(data.year, 10);

        try {
            await API.post('/api/vehicles', data);
            UI.closeModal();
            await this.app.refreshData();
            UI.showToast('Vehicle created successfully', 'success');
        } catch (error) {
            UI.showToast(error.message, 'error');
            return false;
        }
    },

    showCreateModuleDialog() {
        const categories = ['Infotainment', 'Gateway', 'Instrument Cluster', 'Body Control', 'Telematics', 'ADAS', 'Lighting', 'Powertrain', 'Chassis', 'Other'];
        const vehicleChoices = [['', 'Unbound (no demo binding)'], ...this.app.vehicles.map(v => [v.id, `${v.shopLabel} •••• ${v.vinSuffix}`])];

        const html = `
            <form id="create-module-form" class="modal-form">
                ${UI.createField('Module name', 'name', { fullWidth: true })}
                ${UI.createField('Category', 'category', { choices: categories.map(c => [c, c]), fullWidth: true })}
                ${UI.createField('Inventory suffix', 'inventorySuffix', { hint: 'Four characters only; no full serial number.', placeholder: 'X9Y8', fullWidth: true })}
                ${UI.createField('Demo identity binding', 'boundVehicleId', { choices: vehicleChoices, fullWidth: true })}
                <div class="form-group full-width">
                    <label class="checkbox-field">
                        <input type="checkbox" name="isProtected" checked>
                        Mark as protected in the demo only
                    </label>
                </div>
            </form>
        `;

        UI.showModal('Add Module', html, [
            { text: 'Cancel', class: 'btn-secondary', action: 'close' },
            { text: 'Create Module', class: 'btn-primary', action: async () => await this.handleCreateModule() }
        ]);
    },

    async handleCreateModule() {
        const form = document.getElementById('create-module-form');
        if (!form.reportValidity()) return false;

        const data = UI.getFormData(form);
        data.boundVehicleId = data.boundVehicleId || null;
        data.isProtected = form.elements.isProtected.checked;

        try {
            await API.post('/api/modules', data);
            UI.closeModal();
            await this.app.refreshData();
            UI.showToast('Module created successfully', 'success');
        } catch (error) {
            UI.showToast(error.message, 'error');
            return false;
        }
    },

    showCreateWorkOrderDialog() {
        if (this.app.vehicles.length === 0 || this.app.modules.length === 0) {
            UI.showToast('Create at least one vehicle and one module first', 'warning');
            return;
        }

        const vehicleChoices = this.app.vehicles.map(v => [v.id, `${v.shopLabel} •••• ${v.vinSuffix}`]);
        const moduleChoices = this.app.modules.map(m => [m.id, `${m.name} (${m.category})`]);

        const html = `
            <form id="create-work-order-form" class="modal-form">
                ${UI.createField('Vehicle', 'vehicleId', { choices: vehicleChoices, fullWidth: true })}
                ${UI.createField('Module', 'moduleId', { choices: moduleChoices, fullWidth: true })}
                ${UI.createField('Issue summary', 'summary', { hint: 'Do not include customer details or security data.', max: '240', fullWidth: true })}
            </form>
        `;

        UI.showModal('Create Work Order', html, [
            { text: 'Cancel', class: 'btn-secondary', action: 'close' },
            { text: 'Create Work Order', class: 'btn-primary', action: async () => await this.handleCreateWorkOrder() }
        ]);
    },

    async handleCreateWorkOrder() {
        const form = document.getElementById('create-work-order-form');
        if (!form.reportValidity()) return false;

        const data = UI.getFormData(form);

        try {
            await API.post('/api/work-orders', data);
            UI.closeModal();
            await this.app.refreshData();
            UI.showToast('Work order created successfully', 'success');
        } catch (error) {
            UI.showToast(error.message, 'error');
            return false;
        }
    },

    showCreateUserDialog() {
        const roleChoices = [
            ['technician', 'Technician'],
            ['reviewer', 'Reviewer'],
            ['administrator', 'Administrator']
        ];

        const html = `
            <form id="create-user-form" class="modal-form">
                ${UI.createField('Username', 'username', { min: '3', max: '32', hint: 'Letters, numbers, period, underscore, hyphen.', fullWidth: true })}
                ${UI.createField('Role', 'role', { choices: roleChoices, fullWidth: true })}
                ${UI.createField('Temporary password', 'password', { type: 'password', min: '14', max: '128', hint: 'Share securely. User must change on first login.', fullWidth: true })}
            </form>
        `;

        UI.showModal('Create Team Account', html, [
            { text: 'Cancel', class: 'btn-secondary', action: 'close' },
            { text: 'Create Account', class: 'btn-primary', action: async () => await this.handleCreateUser() }
        ]);
    },

    async handleCreateUser() {
        const form = document.getElementById('create-user-form');
        if (!form.reportValidity()) return false;

        const data = UI.getFormData(form);

        try {
            await API.post('/api/users', data);
            UI.closeModal();
            await this.app.refreshData();
            UI.showToast('Team account created successfully', 'success');
        } catch (error) {
            UI.showToast(error.message, 'error');
            return false;
        }
    }
};