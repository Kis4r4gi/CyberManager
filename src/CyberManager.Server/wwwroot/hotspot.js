const sessionKey = 'cm.hotspot.session';
const $ = (id) => document.getElementById(id);
let session = null;
let timer = null;

function show(message, kind = 'ok') {
  const box = $('notice');
  box.textContent = message;
  box.className = 'notice ' + kind;
}

async function api(path, options = {}) {
  const headers = { ...(options.headers || {}) };
  if (options.body && !headers['Content-Type']) headers['Content-Type'] = 'application/json';
  const response = await fetch(path, { ...options, headers });
  const text = await response.text();
  let data = null;
  try { data = text ? JSON.parse(text) : null; } catch { data = text; }
  if (!response.ok) {
    const message = data && typeof data === 'object' && data.error ? data.error : 'No se pudo completar la operación.';
    throw new Error(message);
  }
  return data;
}

function renderSession() {
  const has = !!session;
  $('inactive').classList.toggle('hidden', has);
  $('active').classList.toggle('hidden', !has);
  if (!has) return;
  $('sessionProfile').textContent = `${session.profileName} · ${session.minutes} minutos`;
  $('sessionEnds').textContent = 'Termina: ' + new Date(session.endsUtc).toLocaleString();
  tick();
}

function tick() {
  if (!session) return;
  const remaining = new Date(session.endsUtc).getTime() - Date.now();
  if (remaining <= 0) {
    $('countdown').textContent = '00:00';
    session = null;
    sessionStorage.removeItem(sessionKey);
    renderSession();
    show('El tiempo de la sesión terminó.', 'error');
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

async function loadProfiles() {
  try {
    const profiles = await api('/api/hotspot/profiles');
    $('profilesText').textContent = profiles.length
      ? 'Perfiles: ' + profiles.map((p) => `${p.name} (${p.minutes} min)`).join(' · ')
      : 'No hay perfiles Wi-Fi configurados.';
  } catch (error) { show(error.message, 'error'); }
}

$('loginForm').addEventListener('submit', async (event) => {
  event.preventDefault();
  try {
    session = await api('/api/hotspot/login', {
      method: 'POST',
      body: JSON.stringify({
        code: $('code').value,
        macAddress: $('mac').value || null,
        ipAddress: null
      })
    });
    sessionStorage.setItem(sessionKey, JSON.stringify(session));
    $('code').value = '';
    renderSession();
    show('Sesión Wi-Fi iniciada. El equipo ya puede navegar.');
  } catch (error) { show(error.message, 'error'); }
});

$('logout').addEventListener('click', async () => {
  if (!session) return;
  try {
    await api('/api/hotspot/logout', {
      method: 'POST',
      body: JSON.stringify({ sessionId: session.sessionId })
    });
    session = null;
    sessionStorage.removeItem(sessionKey);
    renderSession();
    show('Sesión finalizada.');
  } catch (error) { show(error.message, 'error'); }
});

const saved = sessionStorage.getItem(sessionKey);
if (saved) {
  try { session = JSON.parse(saved); } catch { sessionStorage.removeItem(sessionKey); }
}
renderSession();
loadProfiles();
timer = setInterval(tick, 1000);
