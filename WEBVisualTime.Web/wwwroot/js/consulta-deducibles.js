(() => {
    const form = document.getElementById('filtros-deducibles');
    form.elements.Producto.addEventListener('change', () => {
        for (const nombre of ['Modulo', 'TipoDefinicion', 'TipoAtributo'])
            form.elements[nombre].value = '';
        form.requestSubmit();
    });
    for (const boton of document.querySelectorAll('[data-deducible-detalle]')) {
        const ficha = document.getElementById(boton.dataset.deducibleDetalle);
        boton.addEventListener('click', () => {
            ficha.hidden = !ficha.hidden;
            boton.setAttribute('aria-expanded', String(!ficha.hidden));
            boton.textContent = ficha.hidden ? 'Ver ficha' : 'Ocultar ficha';
        });
    }
})();
