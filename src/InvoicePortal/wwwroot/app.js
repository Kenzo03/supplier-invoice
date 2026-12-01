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
const baseCurrencySelect = document.getElementById("baseCurrency");
const dateInput = document.getElementById("invoiceDate");
const rateInfo = document.getElementById("rate-info");
const rateValue = document.getElementById("rate-value");
const baseTotal = document.getElementById("base-total");
const baseTotalLabel = document.getElementById("base-total-label");
let currentRateText = null;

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

  const supplierSelect = document.getElementById("supplierId");
  supplierSelect.append(option("", "Select a supplier"));
  suppliers.forEach(s => supplierSelect.append(option(s.id, `${s.code} · ${s.name}`)));

  currencySelect.append(option("", currencies.length ? "Select a currency" : "Currency list unavailable"));
  currencies.forEach(c => currencySelect.append(option(c.code, `${c.code} · ${c.name}`)));

  baseCurrencySelect.append(option("", currencies.length ? "Select a base currency" : "Currency list unavailable"));
  currencies.forEach(c => baseCurrencySelect.append(option(c.code, `${c.code} · ${c.name}`)));
  if (currencies.some(c => c.code === config.baseCurrency)) baseCurrencySelect.value = config.baseCurrency;
  updateBaseCurrencyLabel();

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
  const baseCurrency = baseCurrencySelect.value;
  const date = dateInput.value;
  if (!currency || !baseCurrency || !date) {
    rateRequest++;
    currencySelect.disabled = false;
    currentRateText = null;
    rateValue.value = "";
    updateBaseTotal();
    return showRateInfo("Select invoice currency and date.");
  }

  const id = ++rateRequest;
  currencySelect.disabled = true;
  currentRateText = null;
  rateValue.value = "";
  updateBaseTotal();
  showRateInfo("Getting exchange rate…");
  try {
    const response = await fetch(`/api/rates?currency=${encodeURIComponent(currency)}&baseCurrency=${encodeURIComponent(baseCurrency)}&date=${encodeURIComponent(date)}`);
    const payload = await response.json().catch(() => ({}));
    if (id !== rateRequest) return;

    currentRateText = response.ok ? (payload.rateText ?? String(payload.rate)) : null;
    rateValue.value = response.ok ? String(payload.rate) : "";
    updateBaseTotal();

    if (response.ok && payload.source === "SameCurrency") {
      showRateInfo(`1 ${currency} = 1 ${baseCurrency} · same currency`);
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
    if (id === rateRequest) {
      currentRateText = null;
      rateValue.value = "";
      updateBaseTotal();
      showRateInfo("Portal API is not reachable.", true);
    }
  } finally {
    // A stale request must not unlock the selector while a newer lookup is still running.
    if (id === rateRequest) currencySelect.disabled = false;
  }
}

currencySelect.addEventListener("change", updateRate);
baseCurrencySelect.addEventListener("change", () => {
  updateBaseCurrencyLabel();
  updateRate();
});
dateInput.addEventListener("change", updateRate);

function updateBaseCurrencyLabel() {
  const currency = baseCurrencySelect.value || "not selected";
  baseTotalLabel.textContent = `Base amount (${currency})`;
}

amountInput.addEventListener("blur", () => {
  const value = parseAmount(amountInput.value);
  if (typeof value === "number" && !Number.isNaN(value)) amountInput.value = amountFormat.format(value);
  updateBaseTotal();
});

amountInput.addEventListener("input", () => {
  const start = amountInput.selectionStart;
  if (start === null) {
    updateBaseTotal();
    return;
  }

  const before = amountInput.value.slice(0, start);
  const raw = amountInput.value.replace(/,/g, "");
  // Leave incomplete or invalid edits alone; format valid digits as they are entered.
  if (!/^\d*(\.\d*)?$/.test(raw)) {
    updateBaseTotal();
    return;
  }

  const decimalIndex = raw.indexOf(".");
  const integer = decimalIndex < 0 ? raw : raw.slice(0, decimalIndex);
  const fraction = decimalIndex < 0 ? "" : raw.slice(decimalIndex + 1);
  const grouped = integer.replace(/\B(?=(\d{3})+(?!\d))/g, ",") +
    (decimalIndex < 0 ? "" : `.${fraction}`);
  const charsBeforeCaret = before.replace(/,/g, "").length;

  amountInput.value = grouped;
  let caret = 0;
  let charsSeen = 0;
  while (caret < grouped.length && charsSeen < charsBeforeCaret) {
    if (grouped[caret] !== ",") charsSeen++;
    caret++;
  }
  amountInput.setSelectionRange(caret, caret);
  updateBaseTotal();
});

function updateBaseTotal() {
  const amount = amountInput.value.replace(/[,\s]/g, "");
  const amountMatch = /^(\d+)(?:\.(\d*))?$/.exec(amount);
  const rateMatch = currentRateText && /^(\d+)(?:\.(\d*))?$/.exec(currentRateText);
  if (!amountMatch || !rateMatch || (amountMatch[2] ?? "").length > 2 || !baseCurrencySelect.value) {
    baseTotal.value = "";
    return;
  }

  const amountFraction = amountMatch[2] ?? "";
  const rateFraction = rateMatch[2] ?? "";
  const amountValue = BigInt(amountMatch[1] + amountFraction);
  if (amountValue <= 0n) {
    baseTotal.value = "";
    return;
  }

  const product = amountValue * BigInt(rateMatch[1] + rateFraction);
  const scale = amountFraction.length + rateFraction.length;
  const cents = scale > 2
    ? (product + (10n ** BigInt(scale - 2)) / 2n) / (10n ** BigInt(scale - 2))
    : product * (10n ** BigInt(2 - scale));
  const whole = (cents / 100n).toString().replace(/\B(?=(\d{3})+(?!\d))/g, ",");
  const fraction = (cents % 100n).toString().padStart(2, "0");

  baseTotal.value = `${whole}.${fraction}`;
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
    baseCurrency: data.get("baseCurrency"),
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
