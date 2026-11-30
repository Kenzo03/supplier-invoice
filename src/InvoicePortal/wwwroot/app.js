// Supplier Invoice Portal: plain JavaScript, no framework.
// All server values are inserted with textContent (never innerHTML), so data can't inject HTML.

const form = document.getElementById("invoice-form");
const resultBox = document.getElementById("result");
const submitButton = document.getElementById("submit");
const money = new Intl.NumberFormat("en-US", { minimumFractionDigits: 2, maximumFractionDigits: 2 });
// For the amount field: thousand separators, at least 2 decimals, but never rounds what the user typed
// (10.005 stays 10.005, so the server's "at most 2 decimals" rule still applies).
const amountFormat = new Intl.NumberFormat("en-US", { minimumFractionDigits: 2, maximumFractionDigits: 10 });

const amountInput = document.getElementById("amount");
const currencySelect = document.getElementById("currency");
const dateInput = document.getElementById("invoiceDate");
const rateInfo = document.getElementById("rate-info");

/** "1,000.50" or "1000.5" → 1000.5. Empty → null. Anything else → NaN. */
function parseAmount(text) {
  const plain = text.replace(/[,\s]/g, "");
  if (plain === "") return null;
  return /^\d+(\.\d+)?$/.test(plain) ? Number(plain) : NaN;
}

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

  currencySelect.append(option("", currencies.length ? "Select a currency" : "Currency list unavailable"));
  currencies.forEach(c => currencySelect.append(option(c.code, `${c.code} · ${c.name}`)));

  dateInput.max = localToday();
  dateInput.value = localToday();
}

// --- Rate preview: shows the rate for the selected currency and date before submitting ---

let rateRequest = 0; // only the newest answer is shown if the user changes fields quickly

function showRateInfo(text, isError = false) {
  rateInfo.hidden = !text;
  rateInfo.textContent = text;
  rateInfo.classList.toggle("bad", isError);
}

async function updateRate() {
  const currency = currencySelect.value;
  const date = dateInput.value;
  if (!currency || !date) return showRateInfo("");

  const id = ++rateRequest;
  showRateInfo("Getting exchange rate…");
  try {
    const response = await fetch(`/api/rates?currency=${encodeURIComponent(currency)}&date=${encodeURIComponent(date)}`);
    const payload = await response.json().catch(() => ({}));
    if (id !== rateRequest) return;

    if (response.ok && payload.source === "SameCurrency") {
      showRateInfo(`${currency} is the base currency: rate 1.`);
    } else if (response.ok) {
      // ECB has no rate on weekends/holidays, and today's rate appears around 16:00 CET.
      const note = payload.rateDate === date ? "" : ` (latest rate up to ${date})`;
      showRateInfo(`1 ${currency} = ${payload.rate} ${payload.baseCurrency} · ECB rate of ${payload.rateDate}${note}`);
    } else if (response.status === 400) {
      showRateInfo(Object.values(payload.errors ?? {}).flat().join(" ") || "Check currency and date.", true);
    } else {
      showRateInfo(payload.message ?? "Exchange rate is not available.", true);
    }
  } catch {
    if (id === rateRequest) showRateInfo("Portal API is not reachable.", true);
  }
}

currencySelect.addEventListener("change", updateRate);
dateInput.addEventListener("change", updateRate);

amountInput.addEventListener("blur", () => {
  const value = parseAmount(amountInput.value);
  if (typeof value === "number" && !Number.isNaN(value)) amountInput.value = amountFormat.format(value);
});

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
  const amount = parseAmount(String(data.get("amount") ?? ""));
  if (Number.isNaN(amount)) {
    // Not a number at all: say so here instead of sending it. All business rules stay on the server.
    showFieldErrors({ amount: ["Enter a number, e.g. 1,000.00"] });
    showResult("bad", "Please correct the highlighted fields", "Amount is not a number.");
    return;
  }

  const body = {
    supplierId: Number(data.get("supplierId")) || 0,
    invoiceNumber: data.get("invoiceNumber"),
    currency: data.get("currency"),
    amount,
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
