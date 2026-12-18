using Microsoft.AspNetCore.Http;
using MoneyFlow.DTOs;

namespace MoneyFlow.Interfaces
{
    public interface ICargasManualesManager
    {
        // Lee la hoja "SALDOS", detecta columnas Inicial/Final y extrae el ReportPeriod.
        Task<CargaManualDTO> CargarExcelAsync(IFormFile archivo);

        // Resuelve StationId/TankId y aplica la regla de duplicación Inicial/Final.
        Task<List<MedicionManualDTO>> TransformarFilasAsync(List<FilaCargaManualDTO> filas, string reportPeriod);

        // Inserta las mediciones en [volumetric].[ManualMeasurementEntries] (SqlBulkCopy).
        Task<int> InsertarMedicionesAsync(List<MedicionManualDTO> mediciones);

        // Genera un archivo .sql con los INSERTs individuales.
        Task<byte[]> GenerarScriptInsertsAsync(List<MedicionManualDTO> mediciones);

        // Mapa CR -> IdEstacion desde [dbo].[EstacionesMaestras].
        Task<Dictionary<string, int>> ObtenerMapaEstacionesAsync();

        // Mapa Producto -> (ProductId, TankId) usando mapeo fijo + [dbo].[dim_tanques].
        Task<Dictionary<string, (int ProductId, int TankId)>> ObtenerMapaProductosAsync();

        // Trunca (vacía) la tabla [volumetric].[ManualMeasurementEntries].
        Task<int> TruncarAsync();

        // Devuelve el total de registros en [volumetric].[ManualMeasurementEntries].
        Task<int> ObtenerConteoAsync();
    }
}
