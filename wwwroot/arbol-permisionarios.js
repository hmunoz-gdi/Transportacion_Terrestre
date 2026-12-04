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
    if (panel === arbol) filtrarArbol();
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

const buscarArbol = document.querySelector('[data-buscar-arbol]');
const arbolVacio = document.querySelector('[data-arbol-vacio]');

function normalizarArbol(texto) {
  return texto.normalize('NFD').replace(/\p{M}/gu, '').toUpperCase().trim();
}

function filtrarArbol() {
  const consulta = normalizarArbol(buscarArbol.value);
  const palabras = consulta.split(/\s+/);
  let encontrados = 0;
  for (const fila of arbol.querySelectorAll('[data-economico][data-nombre]')) {
    const numero = normalizarArbol(fila.dataset.economico);
    const nombre = normalizarArbol(fila.dataset.nombre);
    const numeroSinCeros = numero.replace(/^0+(?=\d)/, '');
    fila.hidden = !(palabras.every(palabra => nombre.includes(palabra) || numero.includes(palabra))
      || (/^\d+$/.test(consulta) && numeroSinCeros === consulta.replace(/^0+(?=\d)/, '')));
    if (!fila.hidden) encontrados++;
  }
  arbolVacio.hidden = !consulta || encontrados > 0 || arbol.dataset.carga !== 'lista'
    || !arbol.querySelector('.arbol-lista');
}

buscarArbol.addEventListener('input', filtrarArbol);
