namespace MoneyFlow.Models
{
    public class CargaManualViewModel
    {
        public string NombreArchivo { get; set; } = string.Empty;
        public int TotalFilas { get; set; }
        public int TotalRegistrosGenerados { get; set; }
        public string ReportPeriod { get; set; } = string.Empty;
        public List<string> Errores { get; set; } = new();
        public List<string> Advertencias { get; set; } = new();
    }
}
