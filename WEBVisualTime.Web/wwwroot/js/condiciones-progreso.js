(() => {
    const panel = document.getElementById('avance-condiciones');
    const barra = panel.querySelector('progress');
    const texto = panel.querySelector('[role=status]');
    const aviso = panel.querySelector('small');
    const filas = Number(panel.dataset.filas);
    const etapas = ['Revisando vigencias', 'Aplicando condiciones', 'Verificando resultados'];
    const fecha = document.getElementById('fechaEfecto');
    const confirmar = document.getElementById('confirmar-condiciones');
    if (fecha && confirmar) {
        const validar = () => {
            confirmar.querySelector('button').disabled = fecha.value !== fecha.defaultValue;
        };
        fecha.addEventListener('input', validar);
        window.addEventListener('pageshow', validar);
        validar();
    }
    confirmar?.addEventListener('submit', event => {
        if (fecha && fecha.value !== fecha.defaultValue) {
            event.preventDefault();
            return;
        }
        event.currentTarget.querySelector('button').disabled = true;
        panel.hidden = false;
        texto.textContent = 'Confirmando publicación…';
        barra.removeAttribute('value');
    });

    async function consultar() {
        try {
            const respuesta = await fetch(panel.dataset.url, { cache: 'no-store', headers: { Accept: 'application/json' } });
            if (!respuesta.ok) throw new Error();
            const { estado, pasos } = await respuesta.json();
            if (['Publicada', 'Rechazada'].includes(estado)) {
                window.location.reload();
                return;
            }
            aviso.textContent = '';
            if (pasos == null) {
                barra.removeAttribute('value');
                texto.textContent = 'Esperando la publicación…';
            } else {
                const etapa = Math.floor(pasos / filas);
                barra.value = Math.floor(99 * pasos / (3 * filas));
                texto.textContent = (etapa >= 3 ? 'Confirmando en Oracle' :
                    etapas[etapa] + ' · ' + (pasos % filas) + ' de ' + filas) + ' · ' + barra.value + ' %';
            }
        } catch {
            aviso.textContent = 'No se pudo consultar el avance. Se reintentará automáticamente.';
        }
        setTimeout(consultar, 1500);
    }
    if (['EnCola', 'Publicando'].includes(panel.dataset.estado)) consultar();
})();
