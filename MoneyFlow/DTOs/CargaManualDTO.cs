namespace MoneyFlow.DTOs
{
    // Resultado de cargar y previsualizar el archivo de mediciones manuales.
    public class CargaManualDTO
    {
        public bool Success { get; set; }
        public List<string> Errores { get; set; } = new();
        public List<string> Advertencias { get; set; } = new();
        public int FilasLeidas { get; set; }
        public int RegistrosGenerados { get; set; }
        public int RegistrosConDuplicacion { get; set; }
        public string ReportPeriodDetectado { get; set; } = string.Empty;
        public int MesDetectado { get; set; }
        public int AñoDetectado { get; set; }
        // Todas las filas crudas leídas del Excel. Se devuelven al cliente para
        // poder transformarlas/insertarlas posteriormente en Procesar/GenerarScript.
        public List<FilaCargaManualDTO> Filas { get; set; } = new();
    }
}
