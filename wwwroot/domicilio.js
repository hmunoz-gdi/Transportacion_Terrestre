(async () => {
  const form = document.getElementById('ficha');
  const names = ['estado', 'municipio', 'colonia', 'cp'];
  const fields = names.map(name => form.elements.namedItem(name));
  const lists = names.map(name => document.getElementById('domicilio-' + name));
  const postal = fields[3];
  const normalize = value => value.trim().replace(/\s+/g, ' ').normalize('NFD')
    .replace(/\p{M}/gu, '').toLocaleUpperCase('es-MX');
  const committed = fields.map(field => normalize(field.value));
  let rows = [];

  function suggestions(index) {
    const parents = fields.slice(0, index).map(field => normalize(field.value));
    if (parents.includes('')) return [];
    const matching = rows.filter(row => parents.every((value, i) => normalize(row[names[i]]) === value));
    return [...new Set(matching.map(row => row[names[index]]).filter(Boolean))]
      .sort((a, b) => a.localeCompare(b, 'es-MX'));
  }

  function update(start, suggestPostal = false) {
    for (let i = start; i < names.length; i++) {
      const values = suggestions(i);
      lists[i].replaceChildren(...values.map(value => new Option(value, value)));
      if (i === 3 && suggestPostal && !postal.value && values.length === 1) {
        postal.value = values[0];
      }
    }
  }

  fields.slice(0, -1).forEach((field, index) => {
    field.addEventListener('change', () => {
      const value = normalize(field.value);
      if (committed[index] !== value) {
        committed[index] = value;
        for (let i = index + 1; i < fields.length; i++) {
          fields[i].value = '';
          committed[i] = '';
        }
      }
      update(index + 1, index === 2);
    });
  });

  try {
    const response = await fetch('/permisionarios/catalogo-domicilios', { redirect: 'error' });
    if (!response.ok) throw new Error('Catálogo no disponible');
    rows = await response.json();
    update(0, true);
  } catch {
    const note = document.createElement('p');
    note.className = 'hint';
    note.textContent = 'Las sugerencias de domicilio no están disponibles. Puedes escribir los datos.';
    fields[0].closest('.grid').before(note);
  }
})();
