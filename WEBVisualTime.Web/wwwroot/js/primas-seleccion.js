(() => {
    const form = document.getElementById('seleccion-primas');
    const roles = document.getElementById('paso-roles');
    const offices = document.getElementById('paso-regionales');
    const purga = document.getElementById('paso-eliminar');
    const master = document.getElementById('eliminar-primas');
    const todas = document.getElementById('eliminar-todas');
    const count = name => form.querySelectorAll(`input[name="${name}"]:checked`).length;
    const volume = document.getElementById('volumen');
    const update = () => { volume.textContent = `${Number(volume.dataset.filas).toLocaleString()} filas × ${count('roles')} roles × ${count('regionales')} regionales = ${(Number(volume.dataset.filas) * count('roles') * count('regionales')).toLocaleString()} tarifas`; };
    // Disabled inputs are not submitted: an unchecked purge step sends nothing to delete.
    const sincronizarPurga = () => {
        const activa = master.checked;
        todas.disabled = !activa;
        form.querySelectorAll('input[name="regionalesEliminar"]').forEach(box => { box.disabled = !activa || todas.checked; });
    };
    document.getElementById('siguiente-regionales').addEventListener('click', () => {
        if (!count('roles')) { alert('Seleccione al menos un rol.'); return; }
        roles.hidden = true; offices.hidden = false; update();
    });
    document.getElementById('siguiente-eliminar').addEventListener('click', () => {
        if (!count('roles')) { alert('Seleccione al menos un rol.'); return; }
        if (!count('regionales')) { alert('Seleccione al menos una regional.'); return; }
        offices.hidden = true; purga.hidden = false; sincronizarPurga();
    });
    document.getElementById('volver-roles').addEventListener('click', () => { offices.hidden = true; roles.hidden = false; });
    document.getElementById('volver-regionales').addEventListener('click', () => { purga.hidden = true; offices.hidden = false; });
    master.addEventListener('change', sincronizarPurga);
    todas.addEventListener('change', sincronizarPurga);
    form.addEventListener('change', update);
    form.addEventListener('submit', e => {
        if (!count('roles') || !count('regionales')) { e.preventDefault(); alert('Seleccione al menos un rol y una regional.'); return; }
        if (master.checked && !todas.checked && !count('regionalesEliminar')) { e.preventDefault(); alert('Marque «Todas las regionales» o seleccione al menos una regional de la que eliminar las primas. Para no eliminar nada, desmarque la eliminación.'); }
    });
    sincronizarPurga();
})();
