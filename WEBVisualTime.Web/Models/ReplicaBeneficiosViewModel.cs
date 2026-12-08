using WEBVisualTime.Entidades.ReplicaBeneficios;
namespace WEBVisualTime.Web.Models;
public sealed class ReplicaBeneficiosViewModel
{
    public bool TablasDisponibles { get; set; } = true;
    public bool PuedePreparar { get; set; }
    public bool PuedeEjecutar { get; set; }
    public bool PuedeGenerarReporte { get; set; }
    public int Producto { get; set; }
    public List<BeneficioOpcion> Productos { get; set; } = [];
    public List<BeneficioOpcion> Modulos { get; set; } = [];
    public List<BeneficioResumen> Recientes { get; set; } = [];
    public IReadOnlyList<EventoReplicaBeneficios> Eventos { get; set; } = [];
    public BeneficioEstado? Operacion { get; set; }
}
