namespace MoneyFlow.DTOs
{
    // Fila cruda leída del Excel ("SALDOS"). Representa una estación/producto
    // con sus saldos Inicial y Final del mes detectado.
    public class FilaCargaManualDTO
    {
        public string CR { get; set; } = string.Empty;
        public string Estacion { get; set; } = string.Empty;
        public string Descripcion { get; set; } = string.Empty;
        public decimal? Inicial { get; set; }
        public decimal? Final { get; set; }
    }
}
