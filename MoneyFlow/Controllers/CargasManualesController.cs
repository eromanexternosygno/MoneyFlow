using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using MoneyFlow.DTOs;
using MoneyFlow.Interfaces;
using MoneyFlow.Models;

namespace MoneyFlow.Controllers
{
    [Authorize]
    public class CargasManualesController : Controller
    {
        private readonly ICargasManualesManager _manager;
        private readonly ILogger<CargasManualesController> _logger;

        public CargasManualesController(ICargasManualesManager manager, ILogger<CargasManualesController> logger)
        {
            _manager = manager;
            _logger = logger;
        }

        // GET: CargasManuales/Index
        public IActionResult Index()
        {
            return View(new CargaManualViewModel());
        }

        // POST: CargasManuales/CargarExcel
        // Sube el archivo .xlsx, detecta columnas Inicial/Final y devuelve el preview.
        [HttpPost]
        public async Task<IActionResult> CargarExcel(IFormFile archivo)
        {
            try
            {
                var resultado = await _manager.CargarExcelAsync(archivo);
                return Json(resultado);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "CargasManuales: error al procesar el archivo {Archivo}", archivo?.FileName);
                return Json(new CargaManualDTO
                {
                    Success = false,
                    Errores = { "Error procesando el archivo: " + ex.Message }
                });
            }
        }

        // POST: CargasManuales/Procesar
        // Transforma las filas e inserta en [volumetric].[ManualMeasurementEntries].
        [HttpPost]
        public async Task<IActionResult> Procesar([FromBody] CargaManualProcesarDTO request)
        {
            if (request == null || request.Filas == null || request.Filas.Count == 0)
            {
                return BadRequest(new { success = false, message = "No hay datos para procesar." });
            }

            if (string.IsNullOrWhiteSpace(request.ReportPeriod))
            {
                return BadRequest(new { success = false, message = "No se recibió el ReportPeriod." });
            }

            try
            {
                var mediciones = await _manager.TransformarFilasAsync(request.Filas, request.ReportPeriod);

                if (mediciones.Count == 0)
                {
                    return BadRequest(new { success = false, message = "No se generó ningún registro válido para insertar." });
                }

                int insertados = await _manager.InsertarMedicionesAsync(mediciones);

                return Ok(new
                {
                    success = true,
                    message = $"Se insertaron {insertados} registros en ManualMeasurementEntries.",
                    registrosGenerados = mediciones.Count,
                    registrosInsertados = insertados
                });
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "CargasManuales: error al procesar e insertar");
                return BadRequest(new { success = false, message = "Error al procesar: " + ex.Message });
            }
        }

        // POST: CargasManuales/GenerarScript
        // Genera y descarga un archivo .sql con los INSERTs individuales.
        [HttpPost]
        public async Task<IActionResult> GenerarScript([FromBody] CargaManualProcesarDTO request)
        {
            if (request == null || request.Filas == null || request.Filas.Count == 0)
            {
                return BadRequest(new { success = false, message = "No hay datos para generar el script." });
            }

            if (string.IsNullOrWhiteSpace(request.ReportPeriod))
            {
                return BadRequest(new { success = false, message = "No se recibió el ReportPeriod." });
            }

            try
            {
                var mediciones = await _manager.TransformarFilasAsync(request.Filas, request.ReportPeriod);
                var bytes = await _manager.GenerarScriptInsertsAsync(mediciones);

                string fileName = $"ManualMeasurementEntries_{request.ReportPeriod}_{DateTime.Now:yyyyMMdd_HHmmss}.sql";
                return File(bytes, "application/sql", fileName);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "CargasManuales: error al generar script");
                return BadRequest(new { success = false, message = "Error al generar script: " + ex.Message });
            }
        }

        // GET: CargasManuales/ObtenerEstaciones
        // Lista las estaciones disponibles (CR -> IdEstacion) en JSON.
        [HttpGet]
        public async Task<IActionResult> ObtenerEstaciones()
        {
            try
            {
                var mapa = await _manager.ObtenerMapaEstacionesAsync();
                var lista = mapa
                    .Select(kv => new { cr = kv.Key, idEstacion = kv.Value })
                    .OrderBy(x => x.cr)
                    .ToList();

                return Json(lista);
            }
            catch (Exception ex)
            {
                return BadRequest(new { success = false, message = ex.Message });
            }
        }

        // GET: CargasManuales/ObtenerConteo
        // Devuelve cuántos registros hay en ManualMeasurementEntries.
        [HttpGet]
        public async Task<IActionResult> ObtenerConteo()
        {
            try
            {
                int total = await _manager.ObtenerConteoAsync();
                return Ok(new { total });
            }
            catch (Exception ex)
            {
                return BadRequest(new { success = false, message = ex.Message });
            }
        }

        // POST: CargasManuales/Truncar
        // Vacía la tabla [volumetric].[ManualMeasurementEntries].
        [HttpPost]
        public async Task<IActionResult> Truncar()
        {
            try
            {
                int eliminados = await _manager.TruncarAsync();
                return Ok(new { success = true, message = $"Tabla ManualMeasurementEntries truncada. {eliminados} registro(s) eliminados." });
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "CargasManuales: error al truncar");
                return BadRequest(new { success = false, message = "Error al truncar: " + ex.Message });
            }
        }
    }
}
