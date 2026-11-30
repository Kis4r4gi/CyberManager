const sessionKey = 'cm.hotspot.session';
const zoneKey = 'cm.hotspot.zone';
const $ = (id) => document.getElementById(id);

let config = null;
let session = null;
let tickTimer = null;
let pollTimer = null;

function show(message, kind = 'ok') {
  const box = $('notice');
  box.textContent = message;
  box.className = 'notice ' + kind;
}

function hideNotice() {
  const box = $('notice');
  box.textContent = '';
  box.className = 'notice';
}

async function api(path, options = {}) {
  const headers = { ...(options.headers || {}) };
  if (options.body && !headers['Content-Type']) headers['Content-Type'] = 'application/json';
  const response = await fetch(path, { ...options, headers });
  const text = await response.text();
  let data = null;
  try { data = text ? JSON.parse(text) : null; } catch { data = text; }
  if (!response.ok) {
    const message = data && typeof data === 'object' && data.error
      ? data.error
      : `No se pudo completar la operación (${response.status}).`;
    throw new Error(message);
  }
  return data;
}

function formatBytes(value) {
  let bytes = Number(value) || 0;
  if (bytes <= 0) return '0 MB';
  const units = ['B', 'KB', 'MB', 'GB', 'TB'];
  let unit = 0;
  while (bytes >= 1024 && unit < units.length - 1) {
    bytes /= 1024;
    unit++;
  }
  return `${bytes.toFixed(bytes >= 10 || unit === 0 ? 0 : 1)} ${units[unit]}`;
}

function acceptedTerms() {
  if (!config || !config.requireTerms) return true;
  if ($('acceptTerms').checked) return true;
  show('Debe aceptar las condiciones de uso para conectarse.', 'error');
  return false;
}

function currentZoneId() {
  return config && config.zoneId ? config.zoneId : null;
}

// ---------- configuración del portal ----------

function renderZonePicker() {
  const wrap = $('zonePickerWrap');
  const picker = $('zonePicker');
  const zones = config && Array.isArray(config.zones) ? config.zones : [];
  if (zones.length <= 1) {
    wrap.classList.add('hidden');
    return;
  }
  wrap.classList.remove('hidden');
  picker.innerHTML = '';
  for (const zone of zones) {
    const option = document.createElement('option');
    option.value = String(zone.id);
    option.textContent = zone.ssid ? `${zone.name} (${zone.ssid})` : zone.name;
    if (config.zoneId === zone.id) option.selected = true;
    picker.appendChild(option);
  }
}

function renderTabs() {
  const methods = [
    { id: 'voucher', enabled: config.allowVouchers },
    { id: 'customer', enabled: config.allowCustomerLogin },
    { id: 'trial', enabled: config.freeTrialEnabled }
  ];

  for (const method of methods) {
    const button = $('tabButton' + method.id[0].toUpperCase() + method.id.slice(1));
    const panel = $('panel-' + method.id);
    button.classList.toggle('hidden', !method.enabled);
    if (!method.enabled) panel.classList.add('hidden');
  }

  const first = methods.find((m) => m.enabled);
  if (first) activateTab(first.id);
}

function activateTab(name) {
  for (const tab of document.querySelectorAll('.tab')) {
    tab.classList.toggle('active', tab.dataset.tab === name);
  }
  for (const panel of document.querySelectorAll('.tab-panel')) {
    panel.classList.toggle('hidden', panel.id !== 'panel-' + name);
  }
}

function renderConfig() {
  if (!config) return;
  document.title = `${config.portalTitle || 'Zona WiFi'} · CyberManager`;
  $('portalTitle').textContent = config.portalTitle || 'Zona WiFi';
  $('portalMessage').textContent = config.portalMessage
    || (config.ssid ? `Red: ${config.ssid}` : 'Conéctese a la red WiFi para navegar.');
  $('disabledText').textContent = config.portalMessage || 'El servicio de zona WiFi está desactivado.';

  if (config.portalLogoPath) {
    $('portalLogo').src = config.portalLogoPath;
    $('logoWrap').classList.remove('hidden');
  } else {
    $('logoWrap').classList.add('hidden');
  }

  if (!config.enabled) {
    $('disabledCard').classList.remove('hidden');
    $('portalContent').classList.add('hidden');
    $('tabs').classList.add('hidden');
    return;
  }

  $('disabledCard').classList.add('hidden');
  $('portalContent').classList.remove('hidden');
  $('tabs').classList.remove('hidden');

  if (config.requireTerms) {
    $('termsBox').classList.remove('hidden');
    $('termsText').textContent = config.termsText || 'Al conectarse acepta el uso responsable de la red.';
  } else {
    $('termsBox').classList.add('hidden');
  }

  const profiles = Array.isArray(config.profiles) ? config.profiles : [];
  $('profilesText').textContent = profiles.length
    ? 'Planes disponibles: ' + profiles.map((p) => {
        const speed = p.speedLimitKbps ? ` · ${p.speedLimitKbps} Kbps` : '';
        return `${p.name} (${p.minutes} min${speed})`;
      }).join(' · ')
    : 'No hay planes configurados; consulte en caja.';

  $('trialText').textContent = config.freeTrialEnabled
    ? `Conecte este dispositivo gratis por ${config.freeTrialMinutes} minutos. La prueba se puede usar una sola vez por equipo y zona.`
    : 'La prueba gratuita no está habilitada en esta zona.';

  renderZonePicker();
  renderTabs();
}

async function loadConfig() {
  const query = new URLSearchParams(window.location.search).get('zoneId');
  const stored = sessionStorage.getItem(zoneKey);
  const zoneId = query || stored;
  try {
    config = await api('/api/hotspot/config' + (zoneId ? `?zoneId=${encodeURIComponent(zoneId)}` : ''));
    if (config.zoneId) sessionStorage.setItem(zoneKey, String(config.zoneId));
    renderConfig();
  } catch (error) {
    config = null;
    $('portalContent').classList.add('hidden');
    $('disabledCard').classList.remove('hidden');
    $('disabledText').textContent = error.message;
    show(error.message, 'error');
  }
}

$('zonePicker').addEventListener('change', async (event) => {
  sessionStorage.setItem(zoneKey, event.target.value);
  hideNotice();
  await loadConfig();
});

for (const tab of document.querySelectorAll('.tab')) {
  tab.addEventListener('click', () => activateTab(tab.dataset.tab));
}

// ---------- sesión ----------

function persistSession() {
  if (session) sessionStorage.setItem(sessionKey, JSON.stringify(session));
  else sessionStorage.removeItem(sessionKey);
}

function startedMessage(result) {
  const warning = result.providerWarning ? `\n\nAviso: ${result.providerWarning}` : '';
  show(`Sesión iniciada por ${result.minutes} minutos.${warning}`, result.providerWarning ? 'warn' : 'ok');
}

function renderSession() {
  const has = !!session;
  $('inactive').classList.toggle('hidden', has);
  $('active').classList.toggle('hidden', !has);
  if (!has) {
    $('countdown').textContent = '--:--';
    return;
  }
  $('sessionZone').textContent = session.zoneName ? `Zona: ${session.zoneName}` : '';
  $('sessionProfile').textContent = session.isFreeTrial
    ? `Prueba gratuita · ${session.minutes} minutos`
    : `${session.profileName} · ${session.minutes} minutos`;
  $('sessionEnds').textContent = 'Termina: ' + new Date(session.endsUtc).toLocaleString();
  tick();
}

function tick() {
  if (!session) return;
  const remaining = new Date(session.endsUtc).getTime() - Date.now();
  if (remaining <= 0) {
    $('countdown').textContent = '00:00';
    refreshSession();
    return;
  }
  const total = Math.floor(remaining / 1000);
  const hours = Math.floor(total / 3600);
  const minutes = Math.floor((total % 3600) / 60);
  const seconds = total % 60;
  $('countdown').textContent = hours > 0
    ? `${String(hours).padStart(2, '0')}:${String(minutes).padStart(2, '0')}:${String(seconds).padStart(2, '0')}`
    : `${String(minutes).padStart(2, '0')}:${String(seconds).padStart(2, '0')}`;
}

function applyStatus(status) {
  if (!session) return;
  if (status.status !== 'Active') {
    session = null;
    persistSession();
    renderSession();
    if (status.status === 'Expired') show('El tiempo de la sesión terminó.', 'error');
    else show('La sesión WiFi finalizó.', 'error');
    return;
  }
  session.profileName = status.profileName || session.profileName;
  session.zoneName = status.zoneName || session.zoneName;
  session.endsUtc = status.endsUtc;
  const stats = $('usageStats');
  if (status.showDataUsage) {
    stats.classList.remove('hidden');
    $('bytesIn').textContent = formatBytes(status.bytesIn);
    $('bytesOut').textContent = formatBytes(status.bytesOut);
  } else {
    stats.classList.add('hidden');
  }
  renderSession();
}

async function refreshSession() {
  if (!session || !session.sessionId) return;
  try {
    applyStatus(await api('/api/hotspot/session/' + session.sessionId));
  } catch {
    session = null;
    persistSession();
    renderSession();
  }
}

function startSession(result) {
  session = {
    sessionId: result.sessionId,
    minutes: result.minutes,
    profileName: result.profileName,
    endsUtc: result.endsUtc,
    zoneId: result.zoneId || currentZoneId(),
    zoneName: result.zoneName || (config ? config.zoneName : null),
    isFreeTrial: !!result.isFreeTrial
  };
  persistSession();
  renderSession();
  startedMessage(result);
}

$('loginForm').addEventListener('submit', async (event) => {
  event.preventDefault();
  if (!acceptedTerms()) return;
  try {
    const result = await api('/api/hotspot/login', {
      method: 'POST',
      body: JSON.stringify({
        code: $('code').value,
        macAddress: $('mac').value || null,
        zoneId: currentZoneId(),
        acceptTerms: true
      })
    });
    $('code').value = '';
    startSession(result);
  } catch (error) { show(error.message, 'error'); }
});

$('customerForm').addEventListener('submit', async (event) => {
  event.preventDefault();
  if (!acceptedTerms()) return;
  try {
    const result = await api('/api/hotspot/customer-login', {
      method: 'POST',
      body: JSON.stringify({
        username: $('customerUser').value,
        password: $('customerPassword').value,
        macAddress: $('customerMac').value || null,
        zoneId: currentZoneId(),
        acceptTerms: true
      })
    });
    $('customerPassword').value = '';
    startSession(result);
  } catch (error) { show(error.message, 'error'); }
});

$('trialButton').addEventListener('click', async () => {
  if (!acceptedTerms()) return;
  try {
    const result = await api('/api/hotspot/free-trial', {
      method: 'POST',
      body: JSON.stringify({
        zoneId: currentZoneId(),
        acceptTerms: true
      })
    });
    startSession(result);
  } catch (error) { show(error.message, 'error'); }
});

$('logout').addEventListener('click', async () => {
  if (!session) return;
  try {
    await api('/api/hotspot/logout', {
      method: 'POST',
      body: JSON.stringify({ sessionId: session.sessionId })
    });
  } catch {
    // La sesión pudo haber expirado; el estado local se limpia igual.
  }
  session = null;
  persistSession();
  renderSession();
  show('Sesión finalizada.');
});

// ---------- arranque ----------

const saved = sessionStorage.getItem(sessionKey);
if (saved) {
  try { session = JSON.parse(saved); } catch { sessionStorage.removeItem(sessionKey); }
}
renderSession();
loadConfig();

tickTimer = setInterval(tick, 1000);
pollTimer = setInterval(refreshSession, 5000);
