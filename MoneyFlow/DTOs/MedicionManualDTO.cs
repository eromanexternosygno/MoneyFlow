namespace MoneyFlow.DTOs
{
    // Representa un registro listo para insertar en [volumetric].[ManualMeasurementEntries].
    public class MedicionManualDTO
    {
        public int StationId { get; set; }
        public int TankId { get; set; }
        public string CR { get; set; } = string.Empty;
        // Nombre de la estación (solo informativo, se usa para agrupar en el script).
        public string Estacion { get; set; } = string.Empty;
        public int ProductId { get; set; }
        public string ProductName { get; set; } = string.Empty;
        public decimal FinalManualMeasurement { get; set; }
        public string ReportPeriod { get; set; } = string.Empty;  // 'MMYYYY'
        public int IsMonthlyPeriod { get; set; }  // 1 = Inicial, 0 = Final
        public int Day { get; set; }              // 0 = Inicial, 1 = Final
    }
}
