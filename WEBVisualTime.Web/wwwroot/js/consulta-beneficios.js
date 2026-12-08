(() => {
    const form = document.getElementById('filtros-beneficios');
    const filtrosProducto = ['Modulo', 'Cobertura', 'Beneficio', 'Categoria', 'Rol', 'Prestador', 'Sistema'];
    const dependencias = {
        Ramo: ['Producto', ...filtrosProducto],
        Producto: filtrosProducto,
        Modulo: ['Cobertura']
    };

    for (const [control, dependientes] of Object.entries(dependencias)) {
        form.elements[control].addEventListener('change', () => {
            for (const nombre of dependientes) {
                form.elements[nombre].value = '';
            }
            form.requestSubmit();
        });
    }

    for (const boton of document.querySelectorAll('[data-beneficio-detalle]')) {
        const ficha = document.getElementById(boton.dataset.beneficioDetalle);
        boton.addEventListener('click', () => {
            ficha.hidden = !ficha.hidden;
            boton.setAttribute('aria-expanded', String(!ficha.hidden));
            boton.textContent = ficha.hidden ? 'Ver ficha' : 'Ocultar ficha';
        });
    }
})();
