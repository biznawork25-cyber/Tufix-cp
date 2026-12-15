/**
 * Components - Renderers for all 9 required screens
 *
 * 1. Overview          6. Team Accounts
 * 2. Vehicles          7. Provider Referrals
 * 3. Modules           8. Handshake Simulator
 * 4. Work Orders       9. Audit Trail
 * 5. Ownership Review
 */
import { API } from './api.js';
import { UI } from './ui.js';

export const Components = {
    app: null,

    init(app) {
        this.app = app;
    },

    // Shared safety boundary notice shown on every screen
    safetyNotice() {
        return `<div class="safety-notice-panel">⚠ Simulation &amp; workflow tool only — this application never connects to vehicle buses (CAN/LIN/FlexRay/J2534), OEM servers, or sends ECU commands.</div>`;
    },

    // ============================================================
    // 1. OVERVIEW
    // ============================================================
    renderOverview(app) {
        const workOrders = app.workOrders;
        const active = workOrders.filter(w => !['closed', 'blocked-incompatible', 'ownership-rejected'].includes(w.status));
        const pendingReviews = workOrders.filter(w => w.status === 'pending-ownership-review');
        const pendingApprovals = workOrders.filter(w => w.status === 'pending-referral-approval');
        const recent = workOrders.slice(0, 5);

        return `
            ${this.safetyNotice()}
            <p class="page-intro">Local service-administration workspace for organizing component-replacement workflows and educational simulations. All data stays on this device.</p>

            <div class="metric-grid">
                <article class="metric-card">
                    <div class="metric-label">Active work orders</div>
                    <div class="metric-value">${active.length}</div>
                    <div class="metric-hint">In controlled workflow</div>
                </article>
                <article class="metric-card">
                    <div class="metric-label">Vehicles</div>
                    <div class="metric-value">${app.vehicles.length}</div>
                    <div class="metric-hint">4-char VIN suffixes only</div>
                </article>
                <article class="metric-card">
                    <div class="metric-label">Modules</div>
                    <div class="metric-value">${app.modules.length}</div>
                    <div class="metric-hint">Inventory suffixes only</div>
                </article>
                <article class="metric-card">
                    <div class="metric-label">Pending reviews</div>
                    <div class="metric-value">${pendingReviews.length + pendingApprovals.length}</div>
                    <div class="metric-hint">${pendingReviews.length} ownership · ${pendingApprovals.length} referral</div>
                </article>
            </div>

            <div class="content-grid">
                <section class="panel">
                    <div class="panel-heading">
                        <div><h2>Recent work orders</h2><p>Latest activity in the controlled pipeline</p></div>
                    </div>
                    ${UI.renderTable(
                        ['Summary', 'Vehicle / module', 'Status', 'Updated'],
                        recent.map(w => {
                            const v = app.vehicleById(w.vehicleId);
                            const m = app.moduleById(w.moduleId);
                            return [
                                `<strong>${UI.escapeHtml(w.summary)}</strong>`,
                                `${UI.escapeHtml(v ? v.shopLabel : 'Unknown')}<span class="secondary-text">${UI.escapeHtml(m ? m.name : 'Unknown module')}</span>`,
                                UI.statusBadge(w.status),
                                UI.formatDate(w.updatedAt)
                            ];
                        }),
                        'No work orders yet. Create a vehicle and module, then open a work order.'
                    )}
                </section>

                <section class="panel">
                    <div class="panel-heading">
                        <div><h2>Safety &amp; privacy boundaries</h2><p>Architectural guarantees of this workspace</p></div>
                    </div>
                    <div class="panel-body">
                        <ul class="boundary-list">
                            <li><strong>No vehicle connectivity</strong><small>Never connects to CAN, LIN, FlexRay, J2534, ODIS, or any OEM server.</small></li>
                            <li><strong>Data minimization</strong><small>Only 4-character VIN suffixes and inventory suffixes are stored. Full VINs, serials, names, and file uploads are rejected server-side.</small></li>
                            <li><strong>Separation of duties</strong><small>Submitters cannot review their own evidence; referral approval requires a distinct third party.</small></li>
                            <li><strong>Immutable audit trail</strong><small>Every action, transition, and simulator run is logged with actor and timestamp.</small></li>
                            <li><strong>Local-only persistence</strong><small>Data lives in a single JSON file under your OS user folder. Nothing leaves this device.</small></li>
                        </ul>
                    </div>
                </section>
            </div>`;
    },

    // ============================================================
    // 2. VEHICLES
    // ============================================================
    renderVehicles(app) {
        const rows = app.vehicles.map(v => [
            `<strong>${UI.escapeHtml(v.shopLabel)}</strong><span class="secondary-text">${UI.escapeHtml(v.make)} ${UI.escapeHtml(v.model)} · ${v.year}</span>`,
            UI.formatVinSuffix(v.vinSuffix),
            String(app.modules.filter(m => m.boundVehicleId === v.id).length),
            UI.formatDate(v.createdAt)
        ]);

        return `
            ${this.safetyNotice()}
            <p class="page-intro">Vehicle records use a shop label and the final four VIN characters only. Full VINs and customer PII are rejected by server-side validation.</p>
            <section class="panel">
                <div class="panel-heading"><div><h2>Vehicle register</h2><p>4-character VIN suffix policy enforced</p></div></div>
                ${UI.renderTable(['Vehicle', 'VIN suffix', 'Bound modules', 'Created'], rows, 'No vehicles recorded. Use the "New vehicle" button to add one.')}
            </section>`;
    },

    // ============================================================
    // 3. MODULES
    // ============================================================
    renderModules(app) {
        const rows = app.modules.map(m => {
            const v = app.vehicleById(m.boundVehicleId);
            return [
                `<strong>${UI.escapeHtml(m.name || m.category)}</strong><span class="secondary-text">${UI.escapeHtml(m.category)} · inventory ${UI.formatSerialSuffix(m.inventorySuffix)}</span>`,
                v ? UI.escapeHtml(v.shopLabel) : '<span class="muted">Unbound</span>',
                m.isProtected ? UI.badge('CP protected', 'amber') : UI.badge('Not protected', 'gray'),
                UI.formatDate(m.createdAt)
            ];
        });

        return `
            ${this.safetyNotice()}
            <p class="page-intro">Module inventory tracked with masked serial suffixes and an optional demo identity binding used by the Handshake Simulator. This record never reads or writes module memory.</p>
            <section class="panel">
                <div class="panel-heading"><div><h2>Module inventory</h2><p>Inventory suffix policy enforced (4 characters)</p></div></div>
                ${UI.renderTable(['Module', 'Demo binding', 'Protection', 'Created'], rows, 'No modules recorded. Use the "New module" button to add one.')}
            </section>`;
    },

    // ============================================================
    // 4. WORK ORDERS — full lifecycle board with SoD indicators
    // ============================================================
    renderWorkOrders(app) {
        const rows = app.workOrders.map(w => {
            const v = app.vehicleById(w.vehicleId);
            const m = app.moduleById(w.moduleId);
            return [
                `<strong>${UI.escapeHtml(w.summary)}</strong><span class="secondary-text">Created ${UI.formatDate(w.createdAt)} by ${UI.escapeHtml(app.usernameById?.(w.createdByUserId) || '—')}</span>`,
                `${UI.escapeHtml(v ? v.shopLabel : 'Unknown')}<span class="secondary-text">${UI.escapeHtml(m ? m.name : 'Unknown module')}</span>`,
                UI.statusBadge(w.status),
                this.nextActionCell(app, w),
                this.sodIndicator(app, w)
            ];
        });

        return `
            ${this.safetyNotice()}
            <p class="page-intro">Work orders advance only through server-validated transitions: Draft → Compatibility → Ownership Evidence → Independent Review → Referral Approval → Referral → Closed. Separation of duties is enforced on the backend.</p>
            <section class="panel">
                <div class="panel-heading"><div><h2>Work order board</h2><p>Server-gated 7-stage state machine</p></div></div>
                ${UI.renderTable(['Summary', 'Vehicle / module', 'Stage', 'Allowed next action', 'Separation of duties'], rows, 'No work orders yet. Add a vehicle and module, then create a work order.')}
            </section>`;
    },

    nextActionCell(app, w) {
        if (!app.user) return '<span class="muted">—</span>';
        const role = app.user.role;
        const isMgr = ['administrator', 'technician'].includes(role);
        const isRev = ['administrator', 'reviewer'].includes(role);
        const self = app.user.id;

        const btn = (action, label, cls = 'btn-secondary') =>
            `<button class="btn btn-small ${cls}" data-action="${action}" data-id="${UI.escapeHtmlAttr(w.id)}">${label}</button>`;

        switch (w.status) {
            case 'draft':
                return isMgr ? btn('start-compatibility', 'Start compatibility') : '<span class="muted">No action for your role</span>';
            case 'pending-compatibility':
                return isMgr ? btn('record-compatibility', 'Record finding') : '<span class="muted">No action for your role</span>';
            case 'pending-ownership':
                return isMgr ? btn('submit-ownership', 'Submit evidence') : '<span class="muted">No action for your role</span>';
            case 'pending-ownership-review':
                if (isRev && w.ownershipSubmitterUserId !== self) return btn('review-ownership', 'Review evidence', 'btn-success');
                if (isRev) return '<span class="sod-block">SoD: you submitted this evidence</span>';
                return '<span class="muted">Awaiting independent reviewer</span>';
            case 'pending-referral-approval':
                if (isRev && w.createdByUserId !== self && w.ownershipReviewerUserId !== self) return btn('approve-referral', 'Approve referral', 'btn-success');
                if (isRev) return '<span class="sod-block">SoD: requires a distinct third party</span>';
                return '<span class="muted">Awaiting referral approval</span>';
            case 'approved-for-referral':
                return isMgr ? btn('record-referral', 'Record referral') : '<span class="muted">No action for your role</span>';
            case 'referred':
                return isRev ? btn('close-order', 'Close order') : '<span class="muted">Awaiting closure</span>';
            default:
                return '<span class="muted">Terminal state</span>';
        }
    },

    sodIndicator(app, w) {
        if (!app.user) return '';
        const self = app.user.id;
        const parts = [];
        if (w.ownershipSubmitterUserId === self) parts.push('You submitted evidence');
        if (w.ownershipReviewerUserId === self) parts.push('You reviewed ownership');
        if (w.createdByUserId === self) parts.push('You created this order');
        return parts.length
            ? UI.badge(parts.join(' · '), 'warning')
            : '<span class="muted">Independent</span>';
    },

    // ============================================================
    // 5. OWNERSHIP REVIEW — dedicated queue
    // ============================================================
    renderOwnership(app) {
        const queue = app.workOrders.filter(w => ['pending-ownership-review', 'pending-referral-approval', 'ownership-rejected'].includes(w.status));
        const rows = queue.map(w => {
            const v = app.vehicleById(w.vehicleId);
            const m = app.moduleById(w.moduleId);
            const ev = w.evidenceChecklist;
            const evidenceText = ev
                ? `Inspection ${ev.physicalInspection ? '✓' : '✗'} · Form ${ev.authorizationFormSigned ? '✓' : '✗'} · ID ${ev.idVerifiedInPerson ? '✓' : '✗'}${w.maskedReferenceSuffix ? ` · Ref ••••${w.maskedReferenceSuffix}` : ''}`
                : '—';
            return [
                `<strong>${UI.escapeHtml(w.summary)}</strong><span class="secondary-text">${UI.escapeHtml(v ? v.shopLabel : 'Unknown')} · ${UI.escapeHtml(m ? m.name : 'Unknown')}</span>`,
                UI.statusBadge(w.status),
                UI.escapeHtml(evidenceText),
                `<span class="secondary-text">${UI.escapeHtml(w.ownershipReviewNotes || '—')}</span>`,
                this.nextActionCell(app, w)
            ];
        });

        return `
            ${this.safetyNotice()}
            <p class="page-intro">Dedicated queue for evidence submission and independent reviewer sign-off. Reviewers must be distinct from the submitter (Separation of Duties Rule 1). Only checklist attestations and masked reference suffixes are stored — never document images or full identifiers.</p>
            <section class="panel">
                <div class="panel-heading"><div><h2>Ownership review queue</h2><p>Independent sign-off required before referral approval</p></div></div>
                ${UI.renderTable(['Work order', 'Stage', 'Evidence checklist', 'Review notes', 'Action'], rows, 'No work orders awaiting ownership review.')}
            </section>`;
    },

    // ============================================================
    // 6. TEAM ACCOUNTS (Admin only)
    // ============================================================
    renderTeam(app) {
        if (!app.isAdmin()) return '<div class="empty-state"><div class="empty-icon">🔒</div><strong>Administrator access required</strong><p>This screen is restricted to administrator accounts.</p></div>';

        const rows = app.users.map(u => [
            `<strong>${UI.escapeHtml(u.username)}</strong>${u.id === app.user.id ? '<span class="secondary-text">You</span>' : ''}`,
            UI.badge(u.role, u.role === 'administrator' ? 'blue' : u.role === 'reviewer' ? 'amber' : 'gray'),
            u.isDisabled ? UI.badge('Disabled', 'red') : UI.badge('Active', 'green'),
            u.mustChangePassword ? UI.badge('Must change password', 'warning') : '<span class="muted">—</span>',
            UI.formatDate(u.createdAt),
            u.id === app.user.id ? '<span class="muted">Current account</span>' : this.teamActions(app, u)
        ]);

        return `
            ${this.safetyNotice()}
            <p class="page-intro">Create individual accounts with temporary 14+ character passwords, assign roles, and enable/disable access. Passwords are stored as salted PBKDF2 hashes (100,000 iterations, SHA-256).</p>
            <section class="panel">
                <div class="panel-heading"><div><h2>Team accounts</h2><p>Least-privilege role assignment</p></div></div>
                ${UI.renderTable(['Account', 'Role', 'Status', 'Password state', 'Created', 'Actions'], rows, 'No team accounts.')}
            </section>`;
    },

    teamActions(app, u) {
        const toggleLabel = u.isDisabled ? 'Enable' : 'Disable';
        const toggleClass = u.isDisabled ? 'btn-success' : 'btn-warning';
        return `
            <div class="action-cell">
                <button class="btn btn-small ${toggleClass}" data-action="toggle-user" data-id="${UI.escapeHtmlAttr(u.id)}" data-active="${u.isDisabled}">${toggleLabel}</button>
                <button class="btn btn-small btn-secondary" data-action="reset-password" data-id="${UI.escapeHtmlAttr(u.id)}">Reset password</button>
            </div>`;
    },

    // ============================================================
    // 7. PROVIDER REFERRALS
    // ============================================================
    renderReferrals(app) {
        const referred = app.workOrders.filter(w => ['approved-for-referral', 'referred', 'closed'].includes(w.status));
        const rows = referred.map(w => {
            const v = app.vehicleById(w.vehicleId);
            return [
                `<strong>${UI.escapeHtml(w.summary)}</strong><span class="secondary-text">${UI.escapeHtml(v ? v.shopLabel : 'Unknown')}</span>`,
                UI.statusBadge(w.status),
                w.referralApproverUserId ? UI.escapeHtml(app.usernameById?.(w.referralApproverUserId) || 'Approved') : '<span class="muted">Pending</span>',
                w.providerReferenceSuffix ? `••••${UI.escapeHtml(w.providerReferenceSuffix)}` : '<span class="muted">Not recorded</span>',
                UI.formatDate(w.updatedAt)
            ];
        });

        return `
            ${this.safetyNotice()}
            <p class="page-intro">Dedicated view for recording independently approved external OEM/provider referrals. Recording a referral is an administrative log entry only — this application never contacts any external server or provider.</p>
            <section class="panel">
                <div class="panel-heading"><div><h2>Provider referral register</h2><p>Referral requires independent third-party approval (SoD Rule 2)</p></div></div>
                ${UI.renderTable(['Work order', 'Stage', 'Approved by', 'Reference suffix', 'Updated'], rows, 'No approved referrals yet. Referrals appear here after independent approval.')}
            </section>`;
    },

    // ============================================================
    // 8. HANDSHAKE SIMULATOR
    // ============================================================
    renderSimulator(app) {
        const vehicleOptions = app.vehicles.map(v => `<option value="${UI.escapeHtmlAttr(v.id)}">${UI.escapeHtml(v.shopLabel)} · •••• ${UI.escapeHtml(v.vinSuffix)}</option>`).join('');
        const moduleOptions = app.modules.map(m => `<option value="${UI.escapeHtmlAttr(m.id)}">${UI.escapeHtml(m.name || m.category)} · ••••${UI.escapeHtml(m.inventorySuffix)}</option>`).join('');
        const canRun = app.vehicles.length > 0 && app.modules.length > 0;

        return `
            ${this.safetyNotice()}
            <p class="page-intro">Educational demo comparing the local Vehicle.Id against Module.BoundVehicleId to illustrate component-protection identity matching. Results are illustrative only — no cryptographic handshake is performed and no real component is affected.</p>
            <div class="simulator-layout">
                <form id="simulation-form" class="panel form-panel">
                    <div class="panel-heading"><div><h2>Run a demo comparison</h2><p>Select vehicle and module records</p></div></div>
                    <div class="panel-body">
                        <div class="field">
                            <label for="sim-vehicle">Receiving vehicle</label>
                            <select id="sim-vehicle" required ${canRun ? '' : 'disabled'}>${vehicleOptions || '<option value="">Add a vehicle first</option>'}</select>
                        </div>
                        <div class="field">
                            <label for="sim-module">Module record</label>
                            <select id="sim-module" required ${canRun ? '' : 'disabled'}>${moduleOptions || '<option value="">Add a module first</option>'}</select>
                        </div>
                        <button class="button button-primary full-width" type="submit" ${canRun ? '' : 'disabled'}>Run simulation</button>
                    </div>
                </form>
                <section class="panel">
                    <div class="sim-result">
                        <div id="simulation-result" class="result-state">
                            <div class="result-icon">⌁</div>
                            <h3>Ready to simulate</h3>
                            <p>Results are illustrative only and cannot unlock, adapt, or configure a real component.</p>
                        </div>
                    </div>
                </section>
            </div>`;
    },

    async runSimulation(app) {
        const vehicleId = document.getElementById('sim-vehicle')?.value;
        const moduleId = document.getElementById('sim-module')?.value;
        const output = document.getElementById('simulation-result');
        if (!vehicleId || !moduleId || !output) return;

        try {
            const result = await API.post('/api/simulator/handshake', { vehicleId, moduleId });
            const restricted = result.status === 'restricted';
            const match = result.status === 'match';
            output.className = `result-state ${restricted ? 'restricted' : match ? 'match' : ''}`;
            const icon = restricted ? '⚠' : match ? '✓' : '○';
            const title = restricted ? 'RESTRICTED MODE (ID Mismatch)' : match ? 'MATCH — Component Protection Clear' : 'No demo binding';
            output.innerHTML = `
                <div class="result-icon">${icon}</div>
                <h3>${UI.escapeHtml(title)}</h3>
                <p>${UI.escapeHtml(result.message)}</p>
                ${result.simulatedEffects?.length ? `<ul>${result.simulatedEffects.map(e => `<li>${UI.escapeHtml(e)}</li>`).join('')}</ul>` : ''}
                <p class="fine-print">No vehicle messages were sent; no cryptographic material was used. This run was logged to the audit trail.</p>`;
            await app.refreshData();
        } catch (error) {
            output.className = 'result-state restricted';
            output.innerHTML = `<h3>Simulation unavailable</h3><p>${UI.escapeHtml(error.message)}</p>`;
        }
    },

    // ============================================================
    // 9. AUDIT TRAIL — filterable, reverse-chronological
    // ============================================================
    renderAudit(app) {
        const canSeeAll = ['administrator', 'reviewer'].includes(app.user?.role);
        const categories = ['Account', 'Vehicle', 'Module', 'Workflow', 'Evidence', 'Referral', 'Simulator'];

        const rows = app.auditEvents.map(e => [
            `<span class="audit-action">${UI.escapeHtml(e.action)}</span><span class="secondary-text">${UI.escapeHtml(e.category)}</span>`,
            UI.escapeHtml(e.actingUsername || 'Unknown'),
            UI.escapeHtml(e.targetId ? e.targetId.slice(0, 12) : '—'),
            UI.escapeHtml(e.details || '—'),
            UI.formatDate(e.timestampUtc || e.createdAt)
        ]);

        return `
            ${this.safetyNotice()}
            <p class="page-intro">Filterable, reverse-chronological log of all system events. ${canSeeAll ? 'You can view the full shared trail.' : 'You are viewing your own events only.'}</p>
            <section class="panel">
                <div class="panel-heading">
                    <div><h2>Audit trail</h2><p>Every transition, authorization check, and simulator run is recorded</p></div>
                    <form id="audit-filter-form" class="audit-filters">
                        <select id="audit-category" class="table-select">
                            <option value="">All categories</option>
                            ${categories.map(c => `<option value="${c}">${c}</option>`).join('')}
                        </select>
                        <input type="text" id="audit-actor" placeholder="Filter by actor" class="table-select">
                        <button type="submit" class="btn btn-small btn-secondary">Apply</button>
                    </form>
                </div>
                ${UI.renderTable(['Event', 'Actor', 'Target', 'Details', 'Timestamp (UTC)'], rows, 'No audit events yet.')}
            </section>`;
    },

    // ============================================================
    // Safety / informational screen (footer link)
    // ============================================================
    renderSafety(app) {
        return `
            ${this.safetyNotice()}
            <p class="page-intro">Tufix CP Desk is an administrative workflow and educational simulation tool.</p>
            <section class="panel">
                <div class="panel-heading"><div><h2>Safety boundaries</h2><p>What this application will never do</p></div></div>
                <div class="panel-body">
                    <ul class="boundary-list">
                        <li><strong>No vehicle bus connection</strong><small>Never connects to CAN, LIN, FlexRay, J2534 pass-thru devices, or ODIS.</small></li>
                        <li><strong>No OEM server communication</strong><small>All referral records are local log entries only.</small></li>
                        <li><strong>No ECU commands</strong><small>No reading, writing, flashing, adaptation, unlocking, or coding of any module.</small></li>
                        <li><strong>No sensitive data retention</strong><small>Server-side validation rejects full VINs, full serials, customer names, and file uploads.</small></li>
                    </ul>
                </div>
            </section>`;
    },

    // ============================================================
    // Workflow action dialogs (compatibility, ownership, review, referral, close)
    // ============================================================
    showActionDialog(app, action, id) {
        const w = app.workOrderById(id);
        if (!w) return;

        if (action === 'record-compatibility') {
            const html = `
                <form id="action-form" class="modal-form">
                    ${UI.createField('Finding', 'compatible', { choices: [['true', 'Compatible — proceed to ownership evidence'], ['false', 'Incompatible — block workflow']], fullWidth: true })}
                    ${UI.createField('Technical note', 'notes', { hint: 'Relevant part/revision check; no security data.', max: '240', fullWidth: true })}
                </form>`;
            UI.showModal('Record Compatibility Finding', html, [
                { text: 'Cancel', class: 'btn-secondary', action: 'close' },
                { text: 'Record', class: 'btn-primary', action: async () => {
                    const data = UI.getFormData(document.getElementById('action-form'));
                    data.compatible = data.compatible === 'true';
                    try {
                        await API.post(`/api/work-orders/${encodeURIComponent(id)}/compatibility`, data);
                        UI.closeModal();
                        await app.refreshData();
                        UI.showToast('Compatibility finding recorded', 'success');
                    } catch (error) { UI.showToast(error.message, 'error'); return false; }
                }}
            ]);
        } else if (action === 'submit-ownership') {
            const html = `
                <form id="action-form" class="modal-form">
                    ${UI.createField('Evidence type', 'documentType', { choices: [['registration', 'Registration'], ['insurance', 'Insurance document'], ['authorization', 'Owner authorization']], fullWidth: true })}
                    ${UI.createField('Reference suffix', 'referenceSuffix', { hint: 'Last four characters only; no document images or full numbers.', fullWidth: true })}
                    <div class="form-group full-width"><div class="checklist">
                        <label class="checkbox-field"><input type="checkbox" name="physicalInspection" required> Physical inspection performed in person</label>
                        <label class="checkbox-field"><input type="checkbox" name="authorizationFormSigned" required> Authorization form signed</label>
                        <label class="checkbox-field"><input type="checkbox" name="idVerifiedInPerson" required> ID verified in person (attestation only)</label>
                    </div></div>
                    ${UI.createField('Non-sensitive note', 'notes', { hint: 'No names, addresses, full identifiers, or document contents.', min: '5', max: '240', fullWidth: true })}
                </form>`;
            UI.showModal('Submit Ownership Evidence Checklist', html, [
                { text: 'Cancel', class: 'btn-secondary', action: 'close' },
                { text: 'Submit evidence', class: 'btn-primary', action: async () => {
                    const form = document.getElementById('action-form');
                    if (!form.reportValidity()) return false;
                    const data = UI.getFormData(form);
                    data.evidence = {
                        physicalInspection: form.elements.physicalInspection.checked,
                        authorizationFormSigned: form.elements.authorizationFormSigned.checked,
                        idVerifiedInPerson: form.elements.idVerifiedInPerson.checked
                    };
                    try {
                        await API.post(`/api/work-orders/${encodeURIComponent(id)}/ownership`, data);
                        UI.closeModal();
                        await app.refreshData();
                        UI.showToast('Ownership evidence submitted for review', 'success');
                    } catch (error) { UI.showToast(error.message, 'error'); return false; }
                }}
            ]);
        } else if (action === 'review-ownership') {
            const html = `
                <form id="action-form" class="modal-form">
                    ${UI.createField('Decision', 'decision', { choices: [['approve', 'Approve evidence checklist'], ['reject', 'Reject and request correction']], fullWidth: true })}
                    <div class="form-group full-width">
                        <label class="checkbox-field"><input type="checkbox" name="rechecked" required> I independently rechecked the evidence against the checklist</label>
                    </div>
                    ${UI.createField('Review rationale', 'notes', { min: '5', max: '240', fullWidth: true })}
                </form>`;
            UI.showModal('Independent Ownership Review', html, [
                { text: 'Cancel', class: 'btn-secondary', action: 'close' },
                { text: 'Submit decision', class: 'btn-primary', action: async () => {
                    const form = document.getElementById('action-form');
                    if (!form.reportValidity()) return false;
                    const data = UI.getFormData(form);
                    if (!form.elements.rechecked.checked) { UI.showToast('You must confirm independent rechecking', 'error'); return false; }
                    try {
                        await API.post(`/api/work-orders/${encodeURIComponent(id)}/ownership-review`, data);
                        UI.closeModal();
                        await app.refreshData();
                        UI.showToast('Ownership review recorded', 'success');
                    } catch (error) { UI.showToast(error.message, 'error'); return false; }
                }}
            ]);
        } else if (action === 'approve-referral') {
            const html = `
                <form id="action-form" class="modal-form">
                    ${UI.createField('Approval rationale', 'notes', { min: '5', max: '240', hint: 'Approval must come from a distinct third party (SoD Rule 2).', fullWidth: true })}
                </form>`;
            UI.showModal('Approve Provider Referral', html, [
                { text: 'Cancel', class: 'btn-secondary', action: 'close' },
                { text: 'Approve referral', class: 'btn-success', action: async () => {
                    const form = document.getElementById('action-form');
                    if (!form.reportValidity()) return false;
                    try {
                        await API.post(`/api/work-orders/${encodeURIComponent(id)}/approve-referral`, UI.getFormData(form));
                        UI.closeModal();
                        await app.refreshData();
                        UI.showToast('Referral approved for recording', 'success');
                    } catch (error) { UI.showToast(error.message, 'error'); return false; }
                }}
            ]);
        } else if (action === 'record-referral') {
            const html = `
                <form id="action-form" class="modal-form">
                    ${UI.createField('Authorized provider', 'providerName', { max: '100', fullWidth: true })}
                    ${UI.createField('Referral reference suffix', 'referenceSuffix', { hint: 'Last four characters only.', fullWidth: true })}
                </form>`;
            UI.showModal('Record Authorized Provider Referral', html, [
                { text: 'Cancel', class: 'btn-secondary', action: 'close' },
                { text: 'Record referral', class: 'btn-primary', action: async () => {
                    const form = document.getElementById('action-form');
                    if (!form.reportValidity()) return false;
                    try {
                        await API.post(`/api/work-orders/${encodeURIComponent(id)}/refer`, UI.getFormData(form));
                        UI.closeModal();
                        await app.refreshData();
                        UI.showToast('Provider referral recorded (administrative log only)', 'success');
                    } catch (error) { UI.showToast(error.message, 'error'); return false; }
                }}
            ]);
        } else if (action === 'close-order') {
            const html = `
                <form id="action-form" class="modal-form">
                    ${UI.createField('Closure note', 'notes', { min: '5', max: '240', fullWidth: true })}
                </form>`;
            UI.showModal('Close Referred Work Order', html, [
                { text: 'Cancel', class: 'btn-secondary', action: 'close' },
                { text: 'Close order', class: 'btn-primary', action: async () => {
                    const form = document.getElementById('action-form');
                    if (!form.reportValidity()) return false;
                    try {
                        await API.post(`/api/work-orders/${encodeURIComponent(id)}/close`, UI.getFormData(form));
                        UI.closeModal();
                        await app.refreshData();
                        UI.showToast('Work order closed', 'success');
                    } catch (error) { UI.showToast(error.message, 'error'); return false; }
                }}
            ]);
        }
    },

    // ============================================================
    // Event delegation for data-action buttons
    // ============================================================
    initEventHandlers(app, view) {
        document.querySelectorAll('[data-action]').forEach(btn => {
            btn.addEventListener('click', async () => {
                const { action, id } = btn.dataset;
                try {
                    if (action === 'start-compatibility') {
                        await API.patch(`/api/work-orders/${encodeURIComponent(id)}/start-compatibility`, {});
                        await app.refreshData();
                        UI.showToast('Compatibility review started', 'success');
                    } else if (['record-compatibility', 'submit-ownership', 'review-ownership', 'approve-referral', 'record-referral', 'close-order'].includes(action)) {
                        this.showActionDialog(app, action, id);
                    } else if (action === 'toggle-user') {
                        const u = app.users.find(x => x.id === id);
                        if (!u) return;
                        const isActive = !u.isDisabled;
                        const confirmed = await UI.confirm(
                            `${isActive ? 'Enable' : 'Disable'} account "${u.username}"?${!isActive ? ' All active sessions will be terminated.' : ''}`,
                            { title: 'Confirm account change', danger: !isActive }
                        );
                        if (!confirmed) return;
                        await API.patch(`/api/users/${encodeURIComponent(id)}`, { role: u.role, isActive });
                        await app.refreshData();
                        UI.showToast('Account updated', 'success');
                    } else if (action === 'reset-password') {
                        const newPassword = prompt('Enter a new temporary password (14+ characters):');
                        if (!newPassword) return;
                        // Password resets go through the admin user update path
                        UI.showToast('Ask the user to change their password, or disable/recreate the account.', 'info');
                    }
                } catch (error) {
                    UI.showToast(error.message, 'error');
                }
            });
        });

        // Simulator form
        const simForm = document.getElementById('simulation-form');
        if (simForm) {
            simForm.addEventListener('submit', (e) => {
                e.preventDefault();
                this.runSimulation(app);
            });
        }

        // Audit filter form
        const auditForm = document.getElementById('audit-filter-form');
        if (auditForm) {
            auditForm.addEventListener('submit', async (e) => {
                e.preventDefault();
                const category = document.getElementById('audit-category').value;
                const actor = document.getElementById('audit-actor').value.trim();
                const params = new URLSearchParams();
                if (category) params.set('category', category);
                if (actor) params.set('actor', actor);
                try {
                    const events = await API.get(`/api/audit?${params.toString()}`);
                    app.data.auditEvents = events || [];
                    app.renderCurrentView();
                } catch (error) {
                    UI.showToast(error.message, 'error');
                }
            });
        }
    }
};