const tokenKey = 'cm.store.token';
const $ = (id) => document.getElementById(id);
let token = localStorage.getItem(tokenKey) || '';
let catalog = null;
const cart = new Map();

function escapeHtml(value) {
  return String(value ?? '').replace(/[&<>"']/g, (ch) => ({
    '&': '&amp;', '<': '&lt;', '>': '&gt;', '"': '&quot;', "'": '&#39;'
  })[ch]);
}

function money(value) {
  return '$ ' + Number(value || 0).toLocaleString('en-US', { minimumFractionDigits: 2, maximumFractionDigits: 2 });
}

function show(message, kind = 'ok') {
  const box = $('notice');
  box.textContent = message;
  box.className = 'notice ' + kind;
}

function clearNotice() {
  $('notice').className = 'notice';
  $('notice').textContent = '';
}

async function api(path, options = {}) {
  const headers = { ...(options.headers || {}) };
  if (token) headers['Authorization'] = 'Bearer ' + token;
  if (options.body && !headers['Content-Type']) headers['Content-Type'] = 'application/json';
  const response = await fetch(path, { ...options, headers });
  const text = await response.text();
  let data = null;
  try { data = text ? JSON.parse(text) : null; } catch { data = text; }
  if (!response.ok) {
    if (response.status === 401) signOut();
    const message = data && typeof data === 'object' && data.error ? data.error : 'No se pudo completar la operación.';
    throw new Error(message);
  }
  return data;
}

function signedIn() {
  $('loginCard').classList.toggle('hidden', !!token);
  $('app').classList.toggle('hidden', !token);
}

function signOut() {
  token = '';
  localStorage.removeItem(tokenKey);
  cart.clear();
  signedIn();
}

function renderProducts() {
  if (!catalog) return;
  $('businessName').textContent = catalog.businessName || 'Tienda web';
  $('statRate').textContent = `${catalog.pointsPerUsd} pts = $1`;
  $('products').innerHTML = catalog.products.map((p) => {
    const price = p.pointsPrice > 0 ? `${p.pointsPrice} pts` : money(p.price);
    const badge = p.promoLabel ? `<span class="badge">${escapeHtml(p.promoLabel)}</span>` : '';
    return `<article class="product">
      <div class="product-name">${escapeHtml(p.name)} ${badge}</div>
      <div class="small">${escapeHtml(p.categoryName || 'General')} · ${escapeHtml(p.unit || 'und')}</div>
      <div class="product-price">${price}</div>
      <div class="row">
        <input class="qty" type="number" min="1" step="1" value="1" data-qty="${p.id}" />
        <button data-add="${p.id}">Agregar</button>
      </div>
    </article>`;
  }).join('');

  $('products').querySelectorAll('[data-add]').forEach((button) => {
    button.addEventListener('click', () => {
      const id = Number(button.dataset.add);
      const product = catalog.products.find((p) => p.id === id);
      const input = $('products').querySelector(`[data-qty="${id}"]`);
      const qty = Math.max(1, Math.floor(Number(input.value) || 1));
      const current = cart.get(id) || { product, quantity: 0 };
      current.quantity += qty;
      cart.set(id, current);
      renderCart();
      show(`${product.name} agregado al carrito.`);
    });
  });
}

function renderCart() {
  const rows = [];
  let subtotal = 0;
  cart.forEach(({ product, quantity }) => {
    const total = quantity * product.price;
    subtotal += total;
    rows.push(`<tr><td>${escapeHtml(product.name)}</td><td>${quantity}</td><td>${money(total)}</td></tr>`);
  });
  $('cartBody').innerHTML = rows.length ? rows.join('') : '<tr><td colspan="3" class="muted">Agregue productos del catálogo.</td></tr>';
  const points = Math.max(0, Number($('pointsToUse').value) || 0);
  const maxPoints = Number($('statPoints').textContent.replace(/[^\d]/g, '')) || 0;
  const pointsValue = catalog ? points / catalog.pointsPerUsd : 0;
  $('cartHint').textContent = `Subtotal ${money(subtotal)} · ${points} puntos = ${money(pointsValue)} · saldo disponible ${maxPoints} puntos`;
  $('submitOrder').disabled = cart.size === 0;
}

async function loadAccount() {
  const me = await api('/api/store/me');
  $('statBalance').textContent = money(me.balance);
  $('statPoints').textContent = Number(me.points).toLocaleString();
  $('statMinutes').textContent = Number(me.prepaidMinutes).toLocaleString();
}

async function loadOrders() {
  const orders = await api('/api/store/orders');
  const labels = { 0: 'Pendiente', 1: 'Aprobado', 2: 'Rechazado', 3: 'Cancelado' };
  $('ordersBody').innerHTML = orders.length ? orders.map((o) => `
    <tr>
      <td>${escapeHtml(o.number)}</td>
      <td>${new Date(o.createdUtc).toLocaleString()}</td>
      <td>${money(o.total)}</td>
      <td>${labels[o.status] || o.status}</td>
      <td>${o.status === 0 ? `<button data-cancel="${o.id}">Cancelar</button>` : ''}</td>
    </tr>`).join('') : '<tr><td colspan="5" class="muted">Todavía no hizo pedidos.</td></tr>';

  $('ordersBody').querySelectorAll('[data-cancel]').forEach((button) => {
    button.addEventListener('click', async () => {
      try {
        await api('/api/store/orders/' + button.dataset.cancel, { method: 'DELETE' });
        show('Pedido cancelado.');
        await loadOrders();
      } catch (error) { show(error.message, 'error'); }
    });
  });
}

async function loadAll() {
  try {
    await loadAccount();
    if (!catalog) catalog = await api('/api/store/catalog');
    renderProducts();
    await loadOrders();
    renderCart();
    clearNotice();
  } catch (error) { show(error.message, 'error'); }
}

$('loginForm').addEventListener('submit', async (event) => {
  event.preventDefault();
  clearNotice();
  try {
    const result = await api('/api/store/login', {
      method: 'POST',
      body: JSON.stringify({ username: $('username').value, password: $('password').value })
    });
    token = result.token;
    localStorage.setItem(tokenKey, token);
    $('password').value = '';
    signedIn();
    await loadAll();
  } catch (error) { show(error.message, 'error'); }
});

$('logout').addEventListener('click', (event) => {
  event.preventDefault();
  signOut();
});

$('pointsToUse').addEventListener('input', renderCart);

$('submitOrder').addEventListener('click', async () => {
  clearNotice();
  try {
    const points = Math.max(0, Math.floor(Number($('pointsToUse').value) || 0));
    await api('/api/store/orders', {
      method: 'POST',
      body: JSON.stringify({
        items: Array.from(cart.values()).map(({ product, quantity }) => ({ productId: product.id, quantity })),
        pointsToUse: points,
        stationId: null
      })
    });
    cart.clear();
    $('pointsToUse').value = '0';
    renderCart();
    show('Pedido enviado. La consola debe aprobarlo antes de facturarlo.');
    await loadAccount();
    await loadOrders();
  } catch (error) { show(error.message, 'error'); }
});

$('pinForm').addEventListener('submit', async (event) => {
  event.preventDefault();
  clearNotice();
  try {
    const result = await api('/api/store/pin/redeem', {
      method: 'POST',
      body: JSON.stringify({ code: $('pinCode').value })
    });
    $('pinCode').value = '';
    show(`Tarjeta canjeada: +${result.minutes} min, ${money(result.creditUsd)} de saldo.`);
    await loadAccount();
  } catch (error) { show(error.message, 'error'); }
});

signedIn();
if (token) loadAll();
