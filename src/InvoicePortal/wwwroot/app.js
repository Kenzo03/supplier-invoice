// Supplier Invoice Portal: plain JavaScript, no framework.
// All server values are inserted with textContent (never innerHTML), so data can't inject HTML.

const form = document.getElementById("invoice-form");
const resultBox = document.getElementById("result");
const submitButton = document.getElementById("submit");
const money = new Intl.NumberFormat("en-US", { minimumFractionDigits: 2, maximumFractionDigits: 2 });

async function getJson(url) {
  const response = await fetch(url);
  if (!response.ok) throw new Error(`${url} returned ${response.status}`);
  return response.json();
}

function option(value, text) {
  const o = document.createElement("option");
  o.value = value;
  o.textContent = text;
  return o;
}

function cell(text, className) {
  const td = document.createElement("td");
  td.textContent = text ?? "";
  if (className) td.className = className;
  return td;
}

function localToday() {
  const d = new Date();
  return `${d.getFullYear()}-${String(d.getMonth() + 1).padStart(2, "0")}-${String(d.getDate()).padStart(2, "0")}`;
}

async function loadMasterData() {
  const [config, suppliers, currencies] = await Promise.all([
    getJson("/api/config"), getJson("/api/suppliers"), getJson("/api/currencies"),
  ]);

  document.getElementById("base-currency").textContent = config.baseCurrency;

  const supplierSelect = document.getElementById("supplierId");
  supplierSelect.append(option("", "Select a supplier"));
  suppliers.forEach(s => supplierSelect.append(option(s.id, `${s.code} · ${s.name}`)));

  const currencySelect = document.getElementById("currency");
  currencySelect.append(option("", currencies.length ? "Select a currency" : "Currency list unavailable"));
  currencies.forEach(c => currencySelect.append(option(c.code, `${c.code} · ${c.name}`)));

  document.getElementById("invoiceDate").max = localToday();
}

async function loadTables() {
  const [invoices, logs] = await Promise.all([getJson("/api/invoices"), getJson("/api/logs")]);

  const invoiceRows = invoices.map(i => {
    const tr = document.createElement("tr");
    tr.append(
      cell(i.id),
      cell(i.supplierName),
      cell(i.invoiceNumber),
      cell(i.invoiceDate),
      cell(`${money.format(i.amount)} ${i.currency}`, "num"),
      cell(i.exchangeRate, "num"),
      cell(i.rateDate),
      cell(`${money.format(i.baseAmount)} ${i.baseCurrency}`, "num"),
      cell(i.rateSource),
    );
    return tr;
  });
  document.getElementById("invoices").replaceChildren(...invoiceRows);

  const logRows = logs.map(l => {
    const tr = document.createElement("tr");
    const outcome = cell(l.outcome);
    outcome.className = `badge ${l.outcome === "Created" ? "ok" : "bad"}`;
    tr.append(
      cell(new Date(l.timestamp).toLocaleString()),
      cell(l.invoiceNumber),
      outcome,
      cell(l.durationMs, "num"),
      cell(l.message),
    );
    return tr;
  });
  document.getElementById("logs").replaceChildren(...logRows);
}

function clearErrors() {
  document.querySelectorAll(".error").forEach(p => (p.textContent = ""));
  document.querySelectorAll("[aria-invalid]").forEach(el => el.removeAttribute("aria-invalid"));
}

function showFieldErrors(errors) {
  for (const [field, messages] of Object.entries(errors ?? {})) {
    const p = document.querySelector(`.error[data-for="${field}"]`);
    if (p) p.textContent = messages.join(" ");
    document.getElementById(field)?.setAttribute("aria-invalid", "true");
  }
}

function showResult(kind, title, detail) {
  resultBox.hidden = false;
  resultBox.className = `result ${kind}`;
  const strong = document.createElement("strong");
  strong.textContent = title;
  const p = document.createElement("p");
  p.textContent = detail;
  resultBox.replaceChildren(strong, p);
}

form.addEventListener("submit", async event => {
  event.preventDefault();
  clearErrors();

  const data = new FormData(form);
  const body = {
    supplierId: Number(data.get("supplierId")) || 0,
    invoiceNumber: data.get("invoiceNumber"),
    currency: data.get("currency"),
    amount: data.get("amount") === "" ? null : Number(data.get("amount")),
    invoiceDate: data.get("invoiceDate") || null,
  };

  submitButton.disabled = true;
  submitButton.textContent = "Processing…";
  try {
    const response = await fetch("/api/invoices", {
      method: "POST",
      headers: { "Content-Type": "application/json" },
      body: JSON.stringify(body),
    });
    const payload = await response.json().catch(() => ({}));

    switch (response.status) {
      case 201:
        // Values stay in the form, so pressing the button again shows the duplicate guard.
        showResult("ok", "Invoice created", payload.message);
        break;
      case 400:
        showFieldErrors(payload.errors);
        showResult("bad", "Please correct the highlighted fields", payload.title ?? "Invalid input.");
        break;
      case 409:
        showResult("warn", "Duplicate invoice: not created", payload.message);
        break;
      case 502:
      case 503:
        showResult("bad", `Exchange rate problem (${response.status})`, payload.message);
        break;
      default:
        showResult("bad", `Unexpected error (${response.status})`, payload.message ?? "Please try again.");
    }
  } catch {
    showResult("bad", "Portal API is not reachable.", "Check that the application is running.");
  } finally {
    submitButton.disabled = false;
    submitButton.textContent = "Create ERP invoice";
    loadTables().catch(() => {});
  }
});

loadMasterData()
  .then(loadTables)
  .catch(() => showResult("bad", "Portal API is not reachable.", "Check that the application is running."));
