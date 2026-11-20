const state = {
  vehicles: [],
  modules: [],
  workOrders: [],
  ownershipCases: [],
  referrals: [],
  users: [],
  auditEvents: [],
  currentUser: null,
  view: "dashboard"
};
const titles = {
  dashboard: "Overview",
  vehicles: "Vehicles",
  modules: "Modules",
  "work-orders": "Work orders",
  ownership: "Ownership review",
  team: "Team accounts",
  simulator: "Handshake simulator",
  audit: "Audit trail"
};
const statusLabels = {
  intake: "Intake",
  "compatibility-review": "Compatibility review",
  "ownership-review": "Ownership review",
  "approval-review": "Referral approval",
  "approved-for-referral": "Approved for referral",
  referred: "Referred",
  blocked: "Blocked",
  closed: "Closed"
};
const categories = ["Infotainment", "Instrument cluster", "Gateway", "Body and comfort", "ADAS", "Lighting", "Drivetrain", "Other"];
const $ = (selector, root = document) => root.querySelector(selector);
const esc = value => String(value ?? "").replace(/[&<>"']/g, char => ({
  "&": "&amp;", "<": "&lt;", ">": "&gt;", '"': "&quot;", "'": "&#39;"
}[char]));
const date = value => value ? new Date(value).toLocaleString() : "—";
const vehicleById = id => state.vehicles.find(item => item.id === id);
const moduleById = id => state.modules.find(item => item.id === id);
const canManage = () => ["administrator", "technician"].includes(state.currentUser?.role);
const canReview = () => ["administrator", "reviewer"].includes(state.currentUser?.role);

async function request(path, options = {}) {
  const response = await fetch(path, {
    credentials: "same-origin",
    ...options,
    headers: { "Content-Type": "application/json", ...(options.headers || {}) }
  });
  if (response.status === 401 && !path.startsWith("/api/auth") && !path.startsWith("/api/bootstrap")) {
    showLogin();
    throw new Error("Your session expired. Sign in again.");
  }
  if (!response.ok) {
    const body = await response.json().catch(() => ({}));
    const validation = body.errors ? Object.values(body.errors).flat().join(" ") : "";
    throw new Error(validation || body.error || body.title || `Request failed (${response.status}).`);
  }
  return response.status === 204 ? null : response.json();
}

function showLogin() {
  $("#app-shell").hidden = true;
  $("#login-screen").hidden = false;
}

function showApp() {
  $("#login-screen").hidden = true;
  $("#app-shell").hidden = false;
}

async function refresh() {
  const snapshot = await request("/api/state");
  Object.assign(state, snapshot);
  render();
}

function notice(message) {
  const node = $("#notice");
  node.textContent = message;
  node.hidden = false;
  window.setTimeout(() => { node.hidden = true; }, 5000);
}

function empty(title, detail) {
  return `<div class="empty-state"><div class="empty-icon">＋</div><strong>${esc(title)}</strong><p>${esc(detail)}</p></div>`;
}

function badge(text, kind = "") {
  return `<span class="badge ${kind}">${esc(text)}</span>`;
}

function statusKind(status) {
  if (status === "closed" || status === "approved-for-referral" || status === "referred") return "green";
  if (status === "ownership-review" || status === "approval-review") return "amber";
  if (status === "blocked") return "red";
  return "";
}

function panelTable(headers, rows, noItems) {
  return rows.length
    ? `<div class="table-wrap"><table><thead><tr>${headers.map(item => `<th>${esc(item)}</th>`).join("")}</tr></thead><tbody>${rows.join("")}</tbody></table></div>`
    : empty(noItems[0], noItems[1]);
}

function workOrderAction(order) {
  const button = (action, label, style = "") =>
    `<button class="button button-small ${style}" data-action="${action}" data-id="${esc(order.id)}">${esc(label)}</button>`;
  if (order.status === "intake" && canManage()) return button("start-compatibility", "Start compatibility");
  if (order.status === "compatibility-review" && canManage()) return button("record-compatibility", "Record finding");
  if (order.status === "ownership-review" && canManage()) return button("submit-ownership", "Submit evidence");
  if (order.status === "approval-review" && canReview()) return button("approve-referral", "Approve referral", "button-success");
  if (order.status === "approved-for-referral" && canManage()) return button("create-referral", "Record referral");
  if (order.status === "referred" && canReview()) return button("close-order", "Close order");
  return "";
}

function workOrderRows(items, includeActions = true) {
  return items.map(order => {
    const vehicle = vehicleById(order.vehicleId);
    const module = moduleById(order.moduleId);
    const compatibility = order.compatibilityNote
      ? `<span class="secondary-text">Compatibility: ${esc(order.compatibilityNote)}</span>` : "";
    const referral = state.referrals.find(item => item.workOrderId === order.id);
    const referralText = referral
      ? `<span class="secondary-text">Referred to ${esc(referral.providerName)}</span>` : "";
    return `<tr>
      <td><strong>${esc(order.summary)}</strong><span class="secondary-text">Created ${date(order.createdAt)}</span>${compatibility}${referralText}</td>
      <td>${esc(vehicle?.label || "Unknown")}<span class="secondary-text">${esc(module?.name || "Unknown module")}</span></td>
      <td>${badge(statusLabels[order.status] || order.status, statusKind(order.status))}</td>
      <td>${includeActions ? `<div class="action-cell">${workOrderAction(order) || '<span class="secondary-text">No action available for your role</span>'}</div>` : date(order.updatedAt)}</td>
    </tr>`;
  });
}

function renderDashboard() {
  const recentOrders = state.workOrders.slice(0, 5);
  const pendingCases = state.ownershipCases.filter(item => item.status === "pending").length;
  return `
    <p class="page-intro">Role-based local service records with documented ownership checks and independent approval gates.</p>
    <div class="metric-grid">
      <article class="metric-card"><div class="metric-label">Vehicles</div><div class="metric-value">${state.vehicles.length}</div><div class="metric-hint">VIN suffixes only</div></article>
      <article class="metric-card"><div class="metric-label">Open work orders</div><div class="metric-value">${state.workOrders.filter(item => item.status !== "closed").length}</div><div class="metric-hint">Controlled workflow</div></article>
      <article class="metric-card"><div class="metric-label">Pending ownership reviews</div><div class="metric-value">${pendingCases}</div><div class="metric-hint">Awaiting a separate reviewer</div></article>
      <article class="metric-card"><div class="metric-label">Audit events</div><div class="metric-value">${state.auditEvents.length}</div><div class="metric-hint">Recent activity</div></article>
    </div>
    <div class="content-grid">
      <section class="panel">
        <div class="panel-heading"><div><h2>Recent work orders</h2><p>Workflow actions depend on your assigned role</p></div></div>
        ${panelTable(["Issue", "Vehicle / module", "Status", "Next action"], workOrderRows(recentOrders), ["No work orders yet", "Create a vehicle and module, then open a repair record."])}
      </section>
      <section class="panel">
        <div class="panel-heading"><div><h2>Process controls</h2><p>Evidence and decisions stay reviewable</p></div></div>
        <div class="panel-body"><ul class="boundary-list">
          <li><strong>Technician accounts</strong>Can create work records and submit compatibility and ownership findings.</li>
          <li><strong>Reviewer accounts</strong>Independently review evidence and approve referrals.</li>
          <li><strong>Separation of duties</strong>Submitters cannot review their own ownership evidence or approve their own referral.</li>
          <li><strong>Minimal evidence</strong>Checklist and masked reference only; document images and full IDs are not stored.</li>
          <li><strong>Referral is administrative</strong>The app records a provider referral; it does not contact that provider.</li>
        </ul></div>
      </section>
    </div>`;
}

function renderVehicles() {
  const rows = state.vehicles.map(vehicle => `<tr>
    <td><strong>${esc(vehicle.label)}</strong><span class="secondary-text">${esc(vehicle.make)} ${esc(vehicle.model)} · ${vehicle.year}</span></td>
    <td>•••• ${esc(vehicle.vinSuffix)}</td>
    <td>${state.modules.filter(module => module.boundVehicleId === vehicle.id).length}</td>
    <td>${date(vehicle.createdAt)}</td>
  </tr>`);
  return `<p class="page-intro">Use a shop reference and the final four VIN characters only. No full vehicle identity is retained.</p>
    <section class="panel">${panelTable(["Vehicle", "VIN suffix", "Bound modules", "Added"], rows, ["No vehicles recorded", "Use “New vehicle” to add a repair reference."])}</section>`;
}

function renderModules() {
  const rows = state.modules.map(module => {
    const boundVehicle = vehicleById(module.boundVehicleId);
    return `<tr>
      <td><strong>${esc(module.name)}</strong><span class="secondary-text">${esc(module.category)} · inventory ••••${esc(module.serialSuffix)}</span></td>
      <td>${boundVehicle ? esc(boundVehicle.label) : "Unbound"}</td>
      <td>${module.isProtected ? badge("CP demo", "amber") : badge("Not marked protected")}</td>
      <td>${date(module.createdAt)}</td>
    </tr>`;
  });
  return `<p class="page-intro">Track module inventory with a masked serial suffix. This record never reads or writes module memory.</p>
    <section class="panel">${panelTable(["Module", "Demo identity binding", "Protection", "Added"], rows, ["No modules recorded", "Add a module record to track service work."])}</section>`;
}

function renderWorkOrders() {
  return `<p class="page-intro">Work orders advance only through server-validated transitions. Incompatible findings block the process; referral requires two independent review steps.</p>
    <section class="panel">${panelTable(["Issue", "Vehicle / module", "Status", "Next action"], workOrderRows(state.workOrders), ["No work orders yet", "Add a vehicle and module before creating a work order."])}</section>`;
}

function renderOwnership() {
  const rows = state.ownershipCases.map(item => {
    const vehicle = vehicleById(item.vehicleId);
    const order = state.workOrders.find(work => work.id === item.workOrderId);
    const ownCase = item.submittedBy === state.currentUser.id;
    const reviewAction = item.status === "pending" && canReview() && !ownCase
      ? `<button class="button button-small button-success" data-action="review-ownership" data-id="${esc(item.id)}">Review evidence</button>`
      : item.status === "pending" ? `<span class="secondary-text">Awaiting independent reviewer</span>` : "";
    return `<tr>
      <td><strong>${esc(vehicle?.label || "Unknown vehicle")}</strong><span class="secondary-text">Order ${esc(order?.summary || "—")}</span></td>
      <td>${esc(item.documentType)} · ••••${esc(item.referenceSuffix)}<span class="secondary-text">${esc(item.note)}</span></td>
      <td>${badge(item.status, item.status === "approved" ? "green" : item.status === "rejected" ? "red" : "amber")}</td>
      <td>${date(item.createdAt)}</td>
      <td>${reviewAction}</td>
    </tr>`;
  });
  const content = panelTable(["Vehicle / order", "Evidence record", "Decision", "Submitted", "Action"], rows, ["No ownership cases", "Submit an evidence checklist from a work order in ownership review."]);
  const referrals = state.referrals.map(item => `<tr>
    <td>${esc(state.workOrders.find(order => order.id === item.workOrderId)?.summary || "Unknown order")}</td>
    <td>${esc(item.providerName)}</td>
    <td>••••${esc(item.referenceSuffix)}</td>
    <td>${date(item.createdAt)}</td>
  </tr>`);
  return `<p class="page-intro">Reviewers must recheck the evidence checklist and cannot approve their own submission. Only masked references and checklist outcomes are stored.</p>
    <section class="panel">${content}</section>
    <section class="panel" style="margin-top:16px"><div class="panel-heading"><div><h2>Provider referrals</h2><p>Administrative record only; no provider contact is made</p></div></div>
      ${panelTable(["Work order", "Provider", "Reference suffix", "Recorded"], referrals, ["No referrals recorded", "Approved referrals appear here."])}</section>`;
}

function renderTeam() {
  const rows = state.users.map(user => `<tr>
    <td><strong>${esc(user.username)}</strong>${user.id === state.currentUser.id ? '<span class="secondary-text">You</span>' : ""}</td>
    <td><select class="table-select" data-user-role="${esc(user.id)}" ${user.id === state.currentUser.id ? "disabled" : ""}>
      ${["administrator", "technician", "reviewer"].map(role => `<option value="${role}" ${user.role === role ? "selected" : ""}>${role}</option>`).join("")}
    </select></td>
    <td>${badge(user.isActive ? "Active" : "Disabled", user.isActive ? "green" : "red")}</td>
    <td>${date(user.createdAt)}</td>
    <td>${user.id === state.currentUser.id ? "" : `<button class="button button-small ${user.isActive ? "button-warning" : "button-success"}" data-action="toggle-user" data-id="${esc(user.id)}" data-active="${user.isActive}">${user.isActive ? "Disable" : "Enable"}</button>`}</td>
  </tr>`);
  return `<p class="page-intro">Create individual accounts and grant only the role required for the work. Passwords are stored as salted PBKDF2 hashes.</p>
    <section class="panel">${panelTable(["Account", "Role", "Status", "Created", "Action"], rows, ["No team accounts", "Create a user account to get started."])}</section>`;
}

function renderSimulator() {
  const vehicleOptions = state.vehicles.map(item => `<option value="${esc(item.id)}">${esc(item.label)} · ••••${esc(item.vinSuffix)}</option>`).join("");
  const moduleOptions = state.modules.map(item => `<option value="${esc(item.id)}">${esc(item.name)} · ••••${esc(item.serialSuffix)}</option>`).join("");
  const canRun = state.vehicles.length && state.modules.length;
  return `<p class="page-intro">Illustrative identity comparison only. Results are not a real cryptographic handshake and cannot unlock or adapt a component.</p>
    <div class="simulator-layout">
      <form id="simulation-form" class="panel form-panel">
        <h2>Run a demo comparison</h2><p>Select the receiving vehicle and a module record to show the expected high-level state.</p>
        <div class="field"><label for="sim-vehicle">Receiving vehicle</label><select id="sim-vehicle" required ${canRun ? "" : "disabled"}>${vehicleOptions || '<option value="">Add a vehicle first</option>'}</select></div>
        <div class="field"><label for="sim-module">Module record</label><select id="sim-module" required ${canRun ? "" : "disabled"}>${moduleOptions || '<option value="">Add a module first</option>'}</select></div>
        <button class="button button-primary" type="submit" ${canRun ? "" : "disabled"}>Run simulation</button>
      </form>
      <section class="panel sim-result"><div id="simulation-result" class="result-state"><div class="result-icon">⌁</div><h3>Ready to simulate</h3><p>Results are illustrative only and cannot unlock, adapt, or configure a real component.</p></div></section>
    </div>`;
}

function renderAudit() {
  const rows = state.auditEvents.map(event => `<tr>
    <td><span class="audit-action">${esc(event.action)}</span><span class="secondary-text">${esc(event.entityType)} · ${esc(event.entityId.slice(0, 8))}</span></td>
    <td>${esc(event.actorUsername || "Unknown")}</td>
    <td>${date(event.createdAt)}</td>
  </tr>`);
  return `<p class="page-intro">Account, evidence and workflow events are attributed to the acting user. Reviewers see the shared trail; technicians see their own events.</p>
    <section class="panel">${panelTable(["Event", "Actor", "Timestamp"], rows, ["No activity yet", "Record changes will appear here."])}</section>`;
}

function render() {
  $("#page-title").textContent = titles[state.view];
  $("#current-user").textContent = `${state.currentUser.username} · ${state.currentUser.role}`;
  const admin = state.currentUser.role === "administrator";
  $("#navigation [data-view='team']").hidden = !admin;
  $("#navigation [data-view='simulator']").hidden = !["administrator", "technician"].includes(state.currentUser.role);
  if (state.view === "team" && !admin) state.view = "dashboard";
  if (state.view === "simulator" && !["administrator", "technician"].includes(state.currentUser.role)) state.view = "dashboard";
  $("#page-title").textContent = titles[state.view];
  $("#create-button").hidden = !canManage() || !["vehicles", "modules", "work-orders", "team"].includes(state.view);
  $("#create-button span").textContent = ({
    vehicles: "New vehicle",
    modules: "New module",
    "work-orders": "New work order",
    team: "New account"
  })[state.view] || "New record";
  const views = {
    dashboard: renderDashboard,
    vehicles: renderVehicles,
    modules: renderModules,
    "work-orders": renderWorkOrders,
    ownership: renderOwnership,
    team: renderTeam,
    simulator: renderSimulator,
    audit: renderAudit
  };
  $("#view-container").innerHTML = views[state.view]();
  for (const button of $("#navigation").querySelectorAll("[data-view]")) {
    button.classList.toggle("active", button.dataset.view === state.view);
  }
}

function field(label, name, options = {}) {
  const { hint = "", type = "text", required = true, min = "", max = "", full = false, choices = null } = options;
  const control = choices
    ? `<select id="field-${name}" name="${name}" ${required ? "required" : ""}>${choices.map(([value, text]) => `<option value="${esc(value)}">${esc(text)}</option>`).join("")}</select>`
    : `<input id="field-${name}" name="${name}" type="${type}" ${required ? "required" : ""} ${min ? `min="${min}"` : ""} ${max ? `max="${max}"` : ""}>`;
  return `<div class="field ${full ? "full" : ""}"><label for="field-${name}">${esc(label)}</label>${control}${hint ? `<span class="field-hint">${esc(hint)}</span>` : ""}</div>`;
}

function checks(labels) {
  return `<div class="field full"><div class="checklist">${labels.map(([name, text]) =>
    `<label class="checkbox-field"><input type="checkbox" name="${name}" required> ${esc(text)}</label>`).join("")}</div></div>`;
}

function openDialog(title, action, content) {
  $("#dialog-title").textContent = title;
  $("#dialog-fields").innerHTML = content;
  $("#dialog-error").textContent = "";
  $("#record-form").dataset.action = action;
  $("#record-dialog").showModal();
}

function openCreateDialog() {
  const kind = state.view;
  if (kind === "vehicles") {
    openDialog("Add vehicle", "create-vehicle",
      field("Display label", "label", { hint: "A shop reference; do not include customer names." }) +
      field("VIN suffix", "vinSuffix", { hint: "Final four characters only." }) +
      field("Make", "make") + field("Model", "model") +
      field("Model year", "year", { type: "number", min: "1950", max: String(new Date().getFullYear() + 2) }));
  } else if (kind === "modules") {
    openDialog("Add module", "create-module",
      field("Module name", "name") +
      field("Category", "category", { choices: categories.map(item => [item, item]) }) +
      field("Inventory suffix", "serialSuffix", { hint: "Four characters only; no full serial number." }) +
      field("Demo identity binding", "boundVehicleId", {
        choices: [["", "Unbound"], ...state.vehicles.map(item => [item.id, item.label])], required: false, full: true
      }) +
      `<div class="field full"><label class="checkbox-field"><input name="isProtected" type="checkbox" checked> Mark as protected in the demo only</label></div>`);
  } else if (kind === "work-orders") {
    openDialog("Create work order", "create-work-order",
      field("Vehicle", "vehicleId", { choices: state.vehicles.map(item => [item.id, `${item.label} · ••••${item.vinSuffix}`]), full: true }) +
      field("Module", "moduleId", { choices: state.modules.map(item => [item.id, item.name]), full: true }) +
      field("Issue summary", "summary", { type: "text", hint: "Do not include customer details or security data.", max: "240", full: true }));
  } else if (kind === "team") {
    openDialog("Create team account", "create-user",
      field("Username", "username", { min: "3", max: "32", hint: "Letters, numbers, period, underscore, and hyphen." }) +
      field("Role", "role", { choices: [["technician", "Technician"], ["reviewer", "Reviewer"], ["administrator", "Administrator"]] }) +
      field("Temporary password", "password", { type: "password", min: "14", max: "128", hint: "Share securely and ask the user to change it out of band.", full: true }));
  }
}

function openActionDialog(action, id) {
  if (action === "record-compatibility") {
    openDialog("Compatibility finding", action,
      field("Finding", "compatible", { choices: [["true", "Compatible for service review"], ["false", "Incompatible — block workflow"]], full: true }) +
      field("Technical note", "note", { hint: "Record the relevant part/revision check; do not include security data.", max: "240", full: true }));
  } else if (action === "submit-ownership") {
    openDialog("Submit ownership checklist", action,
      field("Evidence type", "documentType", { choices: [["registration", "Registration"], ["insurance", "Insurance document"], ["authorization", "Owner authorization"]], full: true }) +
      field("Reference suffix", "referenceSuffix", { hint: "Last four characters only; do not store document images or full numbers.", full: true }) +
      checks([
        ["registrationSeen", "Registration or equivalent evidence was inspected in person."],
        ["identityMatched", "Presented identity matched the named owner or authorized representative."],
        ["authorityConfirmed", "Authority to request this repair was confirmed."]
      ]) +
      field("Non-sensitive note", "note", { max: "240", hint: "No names, addresses, full identifiers, or document contents.", full: true }));
  } else if (action === "review-ownership") {
    openDialog("Independent ownership review", action,
      field("Decision", "decision", { choices: [["approved", "Approve evidence checklist"], ["rejected", "Reject and request correction"]], full: true }) +
      checks([["recheckedEvidence", "I independently rechecked the evidence against the checklist."]]) +
      field("Review rationale", "note", { min: "5", max: "240", full: true }));
  } else if (action === "approve-referral") {
    openDialog("Approve provider referral", action,
      field("Approval rationale", "note", { min: "5", max: "240", hint: "Approval is final only after independent ownership review.", full: true }));
  } else if (action === "create-referral") {
    openDialog("Record authorized-provider referral", action,
      field("Authorized provider", "providerName", { max: "100", full: true }) +
      field("Referral reference suffix", "referenceSuffix", { hint: "Last four characters only.", full: true }));
  } else if (action === "close-order") {
    openDialog("Close referred work order", action,
      field("Closure note", "note", { min: "5", max: "240", full: true }));
  } else if (action === "change-password") {
    openDialog("Change your password", action,
      field("Current password", "currentPassword", { type: "password", full: true }) +
      field("New password", "newPassword", { type: "password", min: "14", max: "128", hint: "Use a unique passphrase with at least 14 characters.", full: true }));
  }
  $("#record-form").dataset.id = id;
}

function valuesFrom(form) {
  return Object.fromEntries(new FormData(form).entries());
}

async function saveForm(event) {
  event.preventDefault();
  const form = event.currentTarget;
  if (!form.reportValidity()) return;
  const values = valuesFrom(form);
  const action = form.dataset.action;
  const id = form.dataset.id;
  const bool = name => form.elements[name].checked;
  let endpoint = "";
  let method = "POST";
  let body = values;
  if (action === "create-vehicle") {
    endpoint = "/api/vehicles";
    body.year = Number(values.year);
  } else if (action === "create-module") {
    endpoint = "/api/modules";
    body.boundVehicleId = values.boundVehicleId || null;
    body.isProtected = bool("isProtected");
  } else if (action === "create-work-order") {
    endpoint = "/api/work-orders";
  } else if (action === "create-user") {
    endpoint = "/api/users";
  } else if (action === "record-compatibility") {
    endpoint = `/api/work-orders/${encodeURIComponent(id)}/compatibility`;
    body.compatible = values.compatible === "true";
  } else if (action === "submit-ownership") {
    endpoint = `/api/work-orders/${encodeURIComponent(id)}/ownership-cases`;
    body.registrationSeen = bool("registrationSeen");
    body.identityMatched = bool("identityMatched");
    body.authorityConfirmed = bool("authorityConfirmed");
  } else if (action === "review-ownership") {
    endpoint = `/api/ownership-cases/${encodeURIComponent(id)}/review`;
    body.recheckedEvidence = bool("recheckedEvidence");
  } else if (action === "approve-referral") {
    endpoint = `/api/work-orders/${encodeURIComponent(id)}/approve`;
  } else if (action === "create-referral") {
    endpoint = `/api/work-orders/${encodeURIComponent(id)}/refer`;
  } else if (action === "close-order") {
    endpoint = `/api/work-orders/${encodeURIComponent(id)}/close`;
  } else if (action === "change-password") {
    endpoint = "/api/account/password";
  }
  try {
    await request(endpoint, { method, body: JSON.stringify(body) });
    $("#record-dialog").close();
    await refresh();
    notice("Action recorded in the local audit trail.");
  } catch (error) {
    $("#dialog-error").textContent = error.message;
  }
}

async function runSimulation(event) {
  event.preventDefault();
  const output = $("#simulation-result");
  try {
    const result = await request("/api/simulate", {
      method: "POST",
      body: JSON.stringify({ vehicleId: $("#sim-vehicle").value, moduleId: $("#sim-module").value })
    });
    const restricted = result.status === "restricted-mode";
    const match = result.status === "identity-match";
    output.className = `result-state ${restricted ? "restricted" : match ? "match" : ""}`;
    output.innerHTML = `<div class="result-icon">${restricted ? "⚠" : match ? "✓" : "○"}</div>
      <h3>${restricted ? "Restricted mode (simulated)" : match ? "Identity match (simulated)" : "Not protected (simulated)"}</h3>
      <p>${esc(result.message)}</p>
      ${result.simulatedEffects.length ? `<ul>${result.simulatedEffects.map(item => `<li>${esc(item)}</li>`).join("")}</ul>` : ""}
      <p class="fine-print">No vehicle messages were sent; no cryptographic material was used.</p>`;
  } catch (error) {
    output.className = "result-state restricted";
    output.innerHTML = `<h3>Simulation unavailable</h3><p>${esc(error.message)}</p>`;
  }
}

async function updateUser(id, role, isActive) {
  await request(`/api/users/${encodeURIComponent(id)}`, {
    method: "PATCH",
    body: JSON.stringify({ role, isActive })
  });
  await refresh();
  notice("Account updated.");
}

$("#login-form").addEventListener("submit", async event => {
  event.preventDefault();
  $("#login-error").textContent = "";
  const form = event.currentTarget;
  const values = valuesFrom(form);
  try {
    await request("/api/auth", { method: "POST", body: JSON.stringify(values) });
    form.reset();
    await refresh();
    showApp();
  } catch (error) {
    $("#login-error").textContent = error.message;
  }
});

$("#bootstrap-form").addEventListener("submit", async event => {
  event.preventDefault();
  $("#bootstrap-error").textContent = "";
  const form = event.currentTarget;
  try {
    await request("/api/bootstrap", { method: "POST", body: JSON.stringify(valuesFrom(form)) });
    form.reset();
    await refresh();
    showApp();
  } catch (error) {
    $("#bootstrap-error").textContent = error.message;
  }
});

$("#navigation").addEventListener("click", event => {
  const button = event.target.closest("[data-view]");
  if (!button || button.hidden) return;
  state.view = button.dataset.view;
  render();
});

$(".brand").addEventListener("click", event => {
  event.preventDefault();
  state.view = "dashboard";
  render();
});

$("#create-button").addEventListener("click", openCreateDialog);
$("#change-password-button").addEventListener("click", () => openActionDialog("change-password", ""));
$("#record-form").addEventListener("submit", saveForm);
$("#record-dialog").addEventListener("click", event => {
  if (event.target.closest("[data-close-dialog]")) {
    $("#record-dialog").close();
  }
});
$("#view-container").addEventListener("submit", event => {
  if (event.target.id === "simulation-form") runSimulation(event);
});

document.addEventListener("click", async event => {
  const button = event.target.closest("[data-action]");
  if (!button) return;
  const { action, id } = button.dataset;
  if (action === "record-compatibility" || action === "submit-ownership" ||
      action === "review-ownership" || action === "approve-referral" ||
      action === "create-referral" || action === "close-order") {
    openActionDialog(action, id);
    return;
  }
  try {
    if (action === "start-compatibility") {
      await request(`/api/work-orders/${encodeURIComponent(id)}/status`, {
        method: "PATCH", body: JSON.stringify({ status: "compatibility-review" })
      });
    } else if (action === "toggle-user") {
      const user = state.users.find(item => item.id === id);
      await updateUser(id, user.role, button.dataset.active !== "true");
      return;
    } else {
      return;
    }
    await refresh();
    notice("Workflow status updated.");
  } catch (error) {
    notice(error.message);
  }
});

$("#view-container").addEventListener("change", async event => {
  const userId = event.target.dataset.userRole;
  if (!userId) return;
  const user = state.users.find(item => item.id === userId);
  try {
    await updateUser(userId, event.target.value, user.isActive);
  } catch (error) {
    notice(error.message);
    await refresh();
  }
});

$("#logout-button").addEventListener("click", async () => {
  try {
    await request("/api/logout", { method: "POST", body: "{}" });
  } finally {
    showLogin();
  }
});

window.addEventListener("DOMContentLoaded", async () => {
  try {
    const setup = await request("/api/setup-status");
    $("#bootstrap-form").hidden = !setup.needsAdministrator;
    $("#login-form").hidden = setup.needsAdministrator;
    $("#login-description").textContent = setup.needsAdministrator
      ? "Create the first administrator using the one-time setup code printed in the terminal."
      : "Sign in with your individual technician or reviewer account.";
    if (!setup.needsAdministrator) {
      try {
        await refresh();
        showApp();
        return;
      } catch {
        // A missing session is expected until the user signs in.
      }
    }
    showLogin();
  } catch (error) {
    showLogin();
    $("#login-error").textContent = error.message;
  }
});
