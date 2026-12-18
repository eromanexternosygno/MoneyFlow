namespace MoneyFlow.DTOs
{
    // Cuerpo de petición para Procesar y GenerarScript: las filas crudas
    // previamente cargadas y el ReportPeriod detectado.
    public class CargaManualProcesarDTO
    {
        public List<FilaCargaManualDTO> Filas { get; set; } = new();
        public string ReportPeriod { get; set; } = string.Empty;
    }
}
