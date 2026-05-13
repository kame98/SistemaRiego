const apiUrl = "/api/riego";

const elements = {
  serviceStatus: document.getElementById("serviceStatus"),
  totalCount: document.getElementById("totalCount"),
  lastHumidity: document.getElementById("lastHumidity"),
  lastDistance: document.getElementById("lastDistance"),
  lastReason: document.getElementById("lastReason"),
  recordsBody: document.getElementById("recordsBody"),
  recordForm: document.getElementById("recordForm"),
  formTitle: document.getElementById("formTitle"),
  formMessage: document.getElementById("formMessage"),
  recordId: document.getElementById("recordId"),
  loginPassword: document.getElementById("loginPassword"),
  systemStartedAt: document.getElementById("systemStartedAt"),
  irrigationStartedBy: document.getElementById("irrigationStartedBy"),
  humidityLevel: document.getElementById("humidityLevel"),
  ultrasonicDistanceCm: document.getElementById("ultrasonicDistanceCm"),
  clearButton: document.getElementById("clearButton"),
  refreshButton: document.getElementById("refreshButton")
};

function setStatus(ok, text) {
  elements.serviceStatus.classList.toggle("ok", ok);
  elements.serviceStatus.classList.toggle("error", !ok);
  elements.serviceStatus.querySelector("span:last-child").textContent = text;
}

function toInputDateTime(value) {
  const date = value ? new Date(value) : new Date();
  const offset = date.getTimezoneOffset() * 60000;
  return new Date(date.getTime() - offset).toISOString().slice(0, 16);
}

function fromInputDateTime(value) {
  return value ? new Date(value).toISOString() : new Date().toISOString();
}

function formatDate(value) {
  if (!value) return "--";
  return new Intl.DateTimeFormat("es-GT", {
    dateStyle: "short",
    timeStyle: "medium"
  }).format(new Date(value));
}

function reasonLabel(value) {
  const labels = {
    deteccion_movimiento: "Movimiento",
    tierra_seca: "Tierra seca",
    detenido: "Detenido",
    sin_datos: "Sin datos"
  };
  return labels[value] || value || "--";
}

function reasonClass(value) {
  if (value === "deteccion_movimiento") return "motion";
  if (value === "tierra_seca") return "dry";
  return "stopped";
}

function nullableNumber(value) {
  return value === "" || value === null || value === undefined ? null : Number(value);
}

function getFormData() {
  return {
    "contraseña": elements.loginPassword.value.trim(),
    inicio: fromInputDateTime(elements.systemStartedAt.value),
    motivo: elements.irrigationStartedBy.value,
    humedad: nullableNumber(elements.humidityLevel.value),
    distancia: nullableNumber(elements.ultrasonicDistanceCm.value)
  };
}

function setFormData(record) {
  elements.recordId.value = record.id || "";
  elements.loginPassword.value = record["contraseña"] || "123";
  elements.systemStartedAt.value = toInputDateTime(record.inicio);
  elements.irrigationStartedBy.value = record.motivo || "sin_datos";
  elements.humidityLevel.value = record.humedad ?? "";
  elements.ultrasonicDistanceCm.value = record.distancia ?? "";
  elements.formTitle.textContent = record.id ? `Editando registro #${record.id}` : "Nuevo registro";
  elements.formMessage.textContent = "";
}

function clearForm() {
  setFormData({
    loginPassword: "123",
    systemStartedAt: new Date(),
    irrigationStartedBy: "sin_datos",
    humidityLevel: "",
    ultrasonicDistanceCm: ""
  });
}

function renderMetrics(records) {
  const last = records[0];
  elements.totalCount.textContent = records.length;
  elements.lastHumidity.textContent = last?.humedad ?? "--";
  elements.lastDistance.textContent = last?.distancia != null
    ? `${last.distancia} cm`
    : "--";
  elements.lastReason.textContent = last ? reasonLabel(last.motivo) : "--";
}

function renderTable(records) {
  if (records.length === 0) {
    elements.recordsBody.innerHTML = `<tr><td colspan="7" class="empty">No hay registros todavia.</td></tr>`;
    return;
  }

  elements.recordsBody.innerHTML = records.map(record => `
    <tr>
      <td>${record.id}</td>
      <td>${formatDate(record.inicio)}</td>
      <td><span class="badge ${reasonClass(record.motivo)}">${reasonLabel(record.motivo)}</span></td>
      <td>${record.humedad ?? "--"}</td>
      <td>${record.distancia != null ? `${record.distancia} cm` : "--"}</td>
      <td>${formatDate(record.creado)}</td>
      <td>
        <div class="actions">
          <button class="action-button" type="button" data-action="edit" data-id="${record.id}">Editar</button>
          <button class="action-button delete" type="button" data-action="delete" data-id="${record.id}">Eliminar</button>
        </div>
      </td>
    </tr>
  `).join("");
}

async function loadRecords() {
  try {
    const response = await fetch(apiUrl);
    if (!response.ok) throw new Error(`HTTP ${response.status}`);
    const records = await response.json();
    renderMetrics(records);
    renderTable(records);
    setStatus(true, "Servicio conectado");
    return records;
  } catch (error) {
    setStatus(false, "Sin conexion");
    elements.recordsBody.innerHTML = `<tr><td colspan="7" class="empty">No se pudo cargar: ${error.message}</td></tr>`;
    return [];
  }
}

async function saveRecord(event) {
  event.preventDefault();
  const id = elements.recordId.value;
  const payload = getFormData();
  const method = id ? "PUT" : "POST";
  const url = id ? `${apiUrl}/${id}` : apiUrl;

  try {
    const response = await fetch(url, {
      method,
      headers: { "Content-Type": "application/json" },
      body: JSON.stringify(payload)
    });

    if (!response.ok) throw new Error(`HTTP ${response.status}`);
    elements.formMessage.textContent = id ? "Registro actualizado." : "Registro creado.";
    clearForm();
    await loadRecords();
  } catch (error) {
    elements.formMessage.textContent = `Error al guardar: ${error.message}`;
  }
}

async function handleTableClick(event) {
  const button = event.target.closest("button[data-action]");
  if (!button) return;

  const id = button.dataset.id;
  const action = button.dataset.action;

  if (action === "edit") {
    const response = await fetch(`${apiUrl}/${id}`);
    if (!response.ok) return;
    const record = await response.json();
    setFormData(record);
    window.scrollTo({ top: 0, behavior: "smooth" });
    return;
  }

  if (action === "delete") {
    const confirmed = confirm(`Eliminar registro #${id}?`);
    if (!confirmed) return;

    const response = await fetch(`${apiUrl}/${id}`, { method: "DELETE" });
    if (response.ok) {
      await loadRecords();
    }
  }
}

elements.recordForm.addEventListener("submit", saveRecord);
elements.clearButton.addEventListener("click", clearForm);
elements.refreshButton.addEventListener("click", loadRecords);
elements.recordsBody.addEventListener("click", handleTableClick);

clearForm();
loadRecords();
setInterval(loadRecords, 5000);
