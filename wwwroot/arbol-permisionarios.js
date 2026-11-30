const arbol = document.querySelector('[data-arbol]');

async function cargarArbol(panel) {
  if (panel.dataset.carga) return;
  panel.dataset.carga = 'pendiente';
  panel.setAttribute('aria-busy', 'true');
  panel.textContent = 'Consultando…';
  try {
    const response = await fetch(panel.dataset.url, { redirect: 'error' });
    if (!response.ok) throw new Error('No se pudo consultar.');
    panel.innerHTML = await response.text();
    panel.dataset.carga = 'lista';
  } catch {
    delete panel.dataset.carga;
    panel.textContent = '';
    const message = document.createElement('p');
    message.textContent = 'No se pudo consultar la información.';
    message.setAttribute('role', 'status');
    const retry = document.createElement('button');
    retry.type = 'button';
    retry.className = 'quiet';
    retry.textContent = 'Reintentar';
    retry.addEventListener('click', () => cargarArbol(panel));
    panel.append(message, retry);
  } finally {
    panel.removeAttribute('aria-busy');
  }
}

arbol.addEventListener('toggle', event => {
  if (event.target.matches('details[data-rama][open]'))
    cargarArbol(event.target.querySelector('[data-hijos]'));
}, true);
cargarArbol(arbol);
