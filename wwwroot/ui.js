/**
 * UI Components - Reusable UI primitives (toasts, modals, forms, tables, badges)
 */
export const UI = {
    // Toast notifications
    toastContainer: null,

    initToastContainer() {
        if (!this.toastContainer) {
            this.toastContainer = document.getElementById('toast-container');
            if (!this.toastContainer) {
                this.toastContainer = document.createElement('div');
                this.toastContainer.id = 'toast-container';
                this.toastContainer.className = 'toast-container';
                this.toastContainer.setAttribute('aria-live', 'polite');
                this.toastContainer.setAttribute('aria-atomic', 'true');
                document.body.appendChild(this.toastContainer);
            }
        }
    },

    showToast(message, type = 'info', duration = 5000) {
        this.initToastContainer();
        const toast = document.createElement('div');
        toast.className = `toast toast-${type}`;
        toast.setAttribute('role', 'alert');
        toast.innerHTML = `
            <span class="toast-icon" aria-hidden="true">${this.getToastIcon(type)}</span>
            <span class="toast-message">${this.escapeHtml(message)}</span>
            <button class="toast-close" aria-label="Dismiss">&times;</button>
        `;

        toast.querySelector('.toast-close').onclick = () => this.removeToast(toast);
        this.toastContainer.appendChild(toast);

        // Animate in
        requestAnimationFrame(() => toast.classList.add('show'));

        // Auto remove
        setTimeout(() => this.removeToast(toast), duration);
    },

    removeToast(toast) {
        toast.classList.remove('show');
        toast.addEventListener('transitionend', () => toast.remove(), { once: true });
    },

    getToastIcon(type) {
        const icons = {
            success: '✓',
            error: '✕',
            warning: '⚠',
            info: 'ℹ'
        };
        return icons[type] || icons.info;
    },

    // Modal dialogs
    modalRoot: null,
    modalResolve: null,

    initModal() {
        if (!this.modalRoot) {
            this.modalRoot = document.getElementById('modal-root');
        }
    },

    showModal(title, bodyHtml, buttons = []) {
        this.initModal();
        return new Promise((resolve) => {
            this.modalResolve = resolve;

            const modal = this.modalRoot.querySelector('.modal');
            const backdrop = this.modalRoot.querySelector('.modal-backdrop');

            this.modalRoot.querySelector('#modal-title').textContent = title;
            this.modalRoot.querySelector('#modal-body').innerHTML = bodyHtml;

            const footer = this.modalRoot.querySelector('#modal-footer');
            footer.innerHTML = '';

            buttons.forEach(btn => {
                const button = document.createElement('button');
                button.type = 'button';
                button.className = `btn ${btn.class || 'btn-secondary'}`;
                button.textContent = btn.text;
                button.onclick = async () => {
                    if (btn.action) {
                        const result = await btn.action();
                        if (result !== false) this.closeModal(result);
                    } else {
                        this.closeModal(btn.value);
                    }
                };
                footer.appendChild(button);
            });

            this.modalRoot.classList.remove('hidden');
            backdrop.classList.remove('hidden');
            modal.classList.remove('hidden');

            // Focus first input
            const firstInput = modal.querySelector('input, select, textarea, button');
            if (firstInput) firstInput.focus();

            // ESC to close
            const escHandler = (e) => {
                if (e.key === 'Escape') {
                    this.closeModal();
                    document.removeEventListener('keydown', escHandler);
                }
            };
            document.addEventListener('keydown', escHandler);
        });
    },

    closeModal(result) {
        if (!this.modalRoot) return;
        const modal = this.modalRoot.querySelector('.modal');
        const backdrop = this.modalRoot.querySelector('.modal-backdrop');

        modal.classList.add('hidden');
        backdrop.classList.add('hidden');
        setTimeout(() => this.modalRoot.classList.add('hidden'), 200);

        if (this.modalResolve) {
            this.modalResolve(result);
            this.modalResolve = null;
        }
    },

    // Confirmation dialog
    confirm(message, options = {}) {
        return this.showModal(options.title || 'Confirm Action', `<p>${this.escapeHtml(message)}</p>`, [
            { text: options.cancelText || 'Cancel', class: 'btn-secondary', action: () => false },
            { text: options.confirmText || 'Confirm', class: options.danger ? 'btn-danger' : 'btn-primary', action: () => true }
        ]);
    },

    // Form helpers
    escapeHtml(text) {
        const div = document.createElement('div');
        div.textContent = text;
        return div.innerHTML;
    },

    escapeHtmlAttr(text) {
        return this.escapeHtml(text).replace(/"/g, '&quot;');
    },

    createField(label, name, options = {}) {
        const {
            type = 'text',
            required = true,
            placeholder = '',
            hint = '',
            value = '',
            choices = null,
            min = '',
            max = '',
            fullWidth = false
        } = options;

        const control = choices
            ? `<select name="${name}" ${required ? 'required' : ''} id="field-${name}">
                ${choices.map(([val, txt]) => `<option value="${this.escapeHtmlAttr(val)}" ${val === value ? 'selected' : ''}>${this.escapeHtml(txt)}</option>`).join('')}
               </select>`
            : `<input type="${type}" name="${name}" id="field-${name}" value="${this.escapeHtmlAttr(value)}" ${required ? 'required' : ''} ${min ? `min="${min}"` : ''} ${max ? `max="${max}"` : ''} placeholder="${this.escapeHtmlAttr(placeholder)}">`;

        return `
            <div class="form-group ${fullWidth ? 'full-width' : ''}">
                <label for="field-${name}">${this.escapeHtml(label)}</label>
                ${control}
                ${hint ? `<span class="form-hint">${this.escapeHtml(hint)}</span>` : ''}
            </div>
        `;
    },

    createCheckboxGroup(name, items, required = true) {
        return `
            <div class="form-group full-width">
                <div class="checklist">
                    ${items.map(([id, label]) => `
                        <label class="checkbox-field">
                            <input type="checkbox" name="${name}" value="${id}" ${required ? 'required' : ''}>
                            ${this.escapeHtml(label)}
                        </label>
                    `).join('')}
                </div>
            </div>
        `;
    },

    getFormData(form) {
        const data = {};
        new FormData(form).forEach((value, key) => {
            if (data[key] !== undefined) {
                // Handle multiple values (checkboxes)
                data[key] = Array.isArray(data[key]) ? [...data[key], value] : [data[key], value];
            } else {
                data[key] = value;
            }
        });
        return data;
    },

    // Table rendering
    renderTable(headers, rows, emptyMessage = 'No records found') {
        if (!rows.length) {
            return `<div class="empty-state"><div class="empty-icon">📋</div><strong>No records</strong><p>${this.escapeHtml(emptyMessage)}</p></div>`;
        }

        return `
            <div class="table-wrap">
                <table>
                    <thead>
                        <tr>${headers.map(h => `<th>${this.escapeHtml(h)}</th>`).join('')}</tr>
                    </thead>
                    <tbody>
                        ${rows.map(r => `<tr>${r.map(c => `<td>${c}</td>`).join('')}</tr>`).join('')}
                    </tbody>
                </table>
            </div>
        `;
    },

    // Badge rendering
    badge(text, variant = 'gray') {
        const variants = {
            green: 'badge-green',
            amber: 'badge-amber',
            red: 'badge-red',
            blue: 'badge-blue',
            gray: 'badge-gray',
            warning: 'badge-warning'
        };
        return `<span class="badge ${variants[variant] || variants.gray}">${this.escapeHtml(text)}</span>`;
    },

    // Status badge for work orders
    statusBadge(status) {
        const labels = {
            draft: 'Draft',
            'pending-compatibility': 'Compatibility Review',
            'pending-ownership': 'Ownership Evidence',
            'pending-ownership-review': 'Ownership Review',
            'pending-referral-approval': 'Referral Approval',
            'approved-for-referral': 'Approved for Referral',
            referred: 'Referred',
            closed: 'Closed',
            'blocked-incompatible': 'Blocked - Incompatible',
            'ownership-rejected': 'Ownership Rejected'
        };

        const variants = {
            draft: 'gray',
            'pending-compatibility': 'amber',
            'pending-ownership': 'amber',
            'pending-ownership-review': 'amber',
            'pending-referral-approval': 'amber',
            'approved-for-referral': 'blue',
            referred: 'blue',
            closed: 'green',
            'blocked-incompatible': 'red',
            'ownership-rejected': 'red'
        };

        return this.badge(labels[status] || status, variants[status] || 'gray');
    },

    // Date formatting
    formatDate(dateString) {
        if (!dateString) return '—';
        try {
            return new Date(dateString).toLocaleString(undefined, {
                year: 'numeric', month: 'short', day: 'numeric',
                hour: '2-digit', minute: '2-digit'
            });
        } catch {
            return dateString;
        }
    },

    // VIN suffix display
    formatVinSuffix(suffix) {
        return suffix ? `•••• ${suffix.toUpperCase()}` : '—';
    },

    // Serial suffix display
    formatSerialSuffix(suffix) {
        return suffix ? `••••${suffix.toUpperCase()}` : '—';
    }
};