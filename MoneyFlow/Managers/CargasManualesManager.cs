using ClosedXML.Excel;
using Dapper;
using Microsoft.Data.SqlClient;
using MoneyFlow.DTOs;
using MoneyFlow.Interfaces;
using MoneyFlow.Utilities;
using System.Data;
using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace MoneyFlow.Managers
{
    public class CargasManualesManager : ICargasManualesManager
    {
        // EstacionesMaestras vive en MoneyFlowDb (LocalDb); las tablas volumétricas
        // [volumetric].[ManualMeasurementEntries] y [dbo].[dim_tanques] viven en la
        // base de datos Volumetric (VolumetricDb).
        private readonly string _localConnString;
        private readonly string _volumetricConnString;
        private readonly ILogger<CargasManualesManager> _logger;

        private const string HojaSaldos = "SALDOS";
        private const string CreatedByDefault = "OXXOGASTI";

        public CargasManualesManager(IConfiguration configuration, ILogger<CargasManualesManager> logger)
        {
            _localConnString = configuration.GetConnectionString("LocalDb");
            _volumetricConnString = configuration.GetConnectionString("VolumetricDb");
            _logger = logger;
        }

        private SqlConnection LocalConnection => new SqlConnection(_localConnString);

        private SqlConnection VolumetricConnection => new SqlConnection(_volumetricConnString);

        public async Task<CargaManualDTO> CargarExcelAsync(IFormFile archivo)
        {
            var resultado = new CargaManualDTO();

            if (archivo == null || archivo.Length == 0)
            {
                resultado.Errores.Add("No se recibió ningún archivo.");
                return resultado;
            }

            var extension = Path.GetExtension(archivo.FileName)?.ToLowerInvariant();
            if (extension != ".xlsx")
            {
                resultado.Errores.Add("El archivo debe ser un Excel con extensión .xlsx.");
                return resultado;
            }

            List<FilaCargaManualDTO> filas;
            int mes = 0;
            int año = 0;

            try
            {
                using var ms = new MemoryStream();
                await archivo.CopyToAsync(ms);
                ms.Position = 0;

                using var workbook = new XLWorkbook(ms);

                var hoja = workbook.Worksheets.FirstOrDefault(w =>
                               string.Equals(w.Name, HojaSaldos, StringComparison.OrdinalIgnoreCase))
                           ?? workbook.Worksheets.FirstOrDefault(w =>
                               w.Name.Trim().Equals(HojaSaldos, StringComparison.OrdinalIgnoreCase));

                if (hoja == null)
                {
                    resultado.Errores.Add("No se encontró la hoja 'SALDOS' en el archivo.");
                    return resultado;
                }

                _logger.LogInformation("CargasManuales: usando hoja '{Hoja}'", hoja.Name);

                (int? idxCR, int? idxDescripcion, int? idxEstacion, int? idxInicial, int? idxFinal) = DetectarColumnas(hoja, resultado, ref mes, ref año);

                if (resultado.Errores.Any())
                    return resultado;

                filas = LeerFilas(hoja, idxCR!.Value, idxDescripcion!.Value, idxEstacion, idxInicial, idxFinal);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "CargasManuales: error leyendo el archivo Excel");
                resultado.Errores.Add("No se pudo leer el archivo Excel: " + ex.Message);
                return resultado;
            }

            string reportPeriod = CargasManualesLogic.GenerarReportPeriod(mes, año);

            var transformacion = await TransformarConValidacionAsync(filas, reportPeriod);

            resultado.Success = true;
            resultado.FilasLeidas = filas.Count;
            resultado.RegistrosGenerados = transformacion.Mediciones.Count;
            resultado.RegistrosConDuplicacion = transformacion.ConDuplicacion;
            resultado.ReportPeriodDetectado = reportPeriod;
            resultado.MesDetectado = mes;
            resultado.AñoDetectado = año;
            resultado.Errores.AddRange(transformacion.Errores);
            resultado.Advertencias.AddRange(transformacion.Advertencias);
            resultado.Filas = filas;

            _logger.LogInformation(
                "CargasManuales: {Archivo} -> {Filas} filas, {Registros} registros, ReportPeriod {Periodo}",
                archivo.FileName, filas.Count, resultado.RegistrosGenerados, reportPeriod);

            return resultado;
        }

        public async Task<List<MedicionManualDTO>> TransformarFilasAsync(List<FilaCargaManualDTO> filas, string reportPeriod)
        {
            var transformacion = await TransformarConValidacionAsync(filas, reportPeriod);
            return transformacion.Mediciones;
        }

        public async Task<int> InsertarMedicionesAsync(List<MedicionManualDTO> mediciones)
        {
            if (mediciones == null || mediciones.Count == 0)
                return 0;

            var dt = new DataTable();
            dt.Columns.Add("StationId", typeof(int));
            dt.Columns.Add("TankId", typeof(int));
            dt.Columns.Add("CR", typeof(string));
            dt.Columns.Add("ProductId", typeof(int));
            dt.Columns.Add("ProductName", typeof(string));
            dt.Columns.Add("FinalManualMeasurement", typeof(decimal));
            dt.Columns.Add("ReportPeriod", typeof(string));
            dt.Columns.Add("IsMonthlyPeriod", typeof(int));
            dt.Columns.Add("Day", typeof(int));
            dt.Columns.Add("CreatedBy", typeof(string));
            dt.Columns.Add("Created", typeof(DateTime));
            dt.Columns.Add("LastModifiedBy", typeof(string));
            dt.Columns.Add("LastModified", typeof(DateTime));

            var ahora = DateTime.Now;
            foreach (var m in mediciones)
            {
                dt.Rows.Add(
                    m.StationId,
                    m.TankId,
                    m.CR,
                    m.ProductId,
                    m.ProductName,
                    m.FinalManualMeasurement,
                    m.ReportPeriod,
                    m.IsMonthlyPeriod,
                    m.Day,
                    CreatedByDefault,
                    ahora,
                    DBNull.Value,
                    DBNull.Value);
            }

            using var conn = VolumetricConnection;
            await conn.OpenAsync();

            using var tx = conn.BeginTransaction();
            try
            {
                using var bulk = new SqlBulkCopy(conn, SqlBulkCopyOptions.Default, tx)
                {
                    DestinationTableName = "[volumetric].[ManualMeasurementEntries]",
                    BatchSize = 500,
                    BulkCopyTimeout = 300
                };

                foreach (DataColumn dc in dt.Columns)
                    bulk.ColumnMappings.Add(dc.ColumnName, dc.ColumnName);

                await bulk.WriteToServerAsync(dt);
                tx.Commit();
            }
            catch (Exception ex)
            {
                tx.Rollback();
                _logger.LogError(ex, "CargasManuales: error insertando mediciones");
                throw;
            }

            _logger.LogInformation("CargasManuales: {N} mediciones insertadas en ManualMeasurementEntries", mediciones.Count);
            return mediciones.Count;
        }

        public Task<byte[]> GenerarScriptInsertsAsync(List<MedicionManualDTO> mediciones)
        {
            var sb = new StringBuilder();

            string mesNombre = ObtenerNombreMes(mediciones);

            sb.AppendLine($"-- MEDICIONES MANUALES {mesNombre}");
            sb.AppendLine();
            sb.AppendLine("INSERT INTO [Volumetric].[ManualMeasurementEntries] ([StationId], [TankId], [CR], [ProductId], [ProductName], [FinalManualMeasurement], [ReportPeriod], [IsMonthlyPeriod], [Day], [CreatedBy], [Created], [LastModifiedBy], [LastModified]) VALUES ");
            sb.AppendLine();

            if (mediciones == null || mediciones.Count == 0)
            {
                sb.AppendLine("-- (No hay registros)");
            }
            else
            {
                // Agrupar por CR preservando el orden de primera aparición.
                var grupos = mediciones
                    .GroupBy(m => m.CR, StringComparer.OrdinalIgnoreCase)
                    .ToList();

                int total = mediciones.Count;
                int contador = 0;

                foreach (var grupo in grupos)
                {
                    var primera = grupo.First();
                    sb.AppendLine();
                    sb.AppendLine($"-- ** {primera.CR} - {primera.Estacion} **");

                    var ordenadas = grupo
                        .OrderByDescending(m => m.IsMonthlyPeriod)
                        .ThenBy(m => m.TankId)
                        .ThenBy(m => m.ProductId)
                        .ToList();

                    foreach (var m in ordenadas)
                    {
                        contador++;
                        string terminador = contador == total ? ";" : ",";
                        sb.AppendLine(FormatearValor(m) + terminador);
                    }
                }
            }

            var contenido = Encoding.UTF8.GetBytes(sb.ToString());
            var preamble = Encoding.UTF8.GetPreamble();
            var bytes = new byte[preamble.Length + contenido.Length];
            Buffer.BlockCopy(preamble, 0, bytes, 0, preamble.Length);
            Buffer.BlockCopy(contenido, 0, bytes, preamble.Length, contenido.Length);

            return Task.FromResult(bytes);
        }

        public async Task<Dictionary<string, int>> ObtenerMapaEstacionesAsync()
        {
            var mapa = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);

            const string query = "SELECT cr, IdEstacion FROM [dbo].[EstacionesMaestras]";

            using var conn = LocalConnection;
            var filas = await conn.QueryAsync<EstacionRow>(query);

            foreach (var fila in filas)
            {
                if (string.IsNullOrWhiteSpace(fila.CR))
                    continue;

                mapa[fila.CR.Trim()] = fila.IdEstacion;
            }

            return mapa;
        }

        public async Task<Dictionary<string, (int ProductId, int TankId)>> ObtenerMapaProductosAsync()
        {
            var mapa = new Dictionary<string, (int ProductId, int TankId)>(StringComparer.OrdinalIgnoreCase);

            foreach (var kv in CargasManualesLogic.ProductosFijos)
                mapa[kv.Key] = kv.Value;

            try
            {
                const string query = "SELECT Producto, TanqueId FROM [dbo].[dim_tanques] WHERE Estado = 1";

                using var conn = VolumetricConnection;
                var filas = await conn.QueryAsync<TanqueRow>(query);

                foreach (var fila in filas)
                {
                    var nombre = CargasManualesLogic.NormalizarProducto(fila.Producto);
                    if (string.IsNullOrEmpty(nombre))
                        continue;

                    if (mapa.TryGetValue(nombre, out var actual))
                        mapa[nombre] = (actual.ProductId, fila.TanqueId);
                }
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "CargasManuales: error leyendo [dbo].[dim_tanques]");
            }

            return mapa;
        }

        // Trunca (vacía) la tabla [volumetric].[ManualMeasurementEntries] y devuelve
        // cuántos registros había antes de limpiarla.
        public async Task<int> TruncarAsync()
        {
            using var conn = VolumetricConnection;
            await conn.OpenAsync();

            int previos = await conn.ExecuteScalarAsync<int>(
                "SELECT COUNT(*) FROM [volumetric].[ManualMeasurementEntries];");

            await conn.ExecuteAsync("TRUNCATE TABLE [volumetric].[ManualMeasurementEntries];");

            _logger.LogInformation("CargasManuales: ManualMeasurementEntries truncada ({Registros} registros eliminados)", previos);

            return previos;
        }

        // Devuelve el total de registros existentes en [volumetric].[ManualMeasurementEntries].
        public async Task<int> ObtenerConteoAsync()
        {
            using var conn = VolumetricConnection;
            return await conn.ExecuteScalarAsync<int>(
                "SELECT COUNT(*) FROM [volumetric].[ManualMeasurementEntries];");
        }

        // ----- Lógica de transformación con validación -----

        private async Task<ResultadoTransformacion> TransformarConValidacionAsync(List<FilaCargaManualDTO> filas, string reportPeriod)
        {
            var resultado = new ResultadoTransformacion();

            if (filas == null || filas.Count == 0)
                return resultado;

            var mapaEstaciones = await ObtenerMapaEstacionesAsync();
            var mapaProductos = await ObtenerMapaProductosAsync();

            for (int i = 0; i < filas.Count; i++)
            {
                var fila = filas[i];
                int numFila = i + 2; // fila 1 = encabezado

                if (string.IsNullOrWhiteSpace(fila.CR))
                {
                    resultado.Errores.Add($"Fila {numFila}: CR vacío.");
                    continue;
                }

                var cr = fila.CR.Trim();

                if (!mapaEstaciones.TryGetValue(cr, out int stationId))
                {
                    resultado.Errores.Add($"Fila {numFila}: CR '{cr}' no existe en EstacionesMaestras.");
                    continue;
                }

                var producto = CargasManualesLogic.ResolverProducto(fila.Descripcion, mapaProductos);
                if (producto == null)
                {
                    resultado.Errores.Add($"Fila {numFila}: Producto '{fila.Descripcion}' no reconocido.");
                    continue;
                }

                bool tieneInicial = fila.Inicial.HasValue;
                bool tieneFinal = fila.Final.HasValue;

                if (!tieneInicial && !tieneFinal)
                {
                    resultado.Advertencias.Add($"Fila {numFila}: CR '{cr}' sin valores Inicial ni Final (fila ignorada).");
                    continue;
                }

                if (tieneInicial && tieneFinal)
                    resultado.ConDuplicacion++;

                var mediciones = CargasManualesLogic.GenerarMediciones(
                    fila, stationId, producto.Value.TankId, producto.Value.ProductId, producto.Value.ProductName, reportPeriod);

                resultado.Mediciones.AddRange(mediciones);
            }

            return resultado;
        }

        // ----- Detección de columnas -----

        private (int? idxCR, int? idxDescripcion, int? idxEstacion, int? idxInicial, int? idxFinal)
            DetectarColumnas(IXLWorksheet hoja, CargaManualDTO resultado, ref int mes, ref int año)
        {
            int lastColumn = hoja.LastColumnUsed()?.ColumnNumber() ?? 0;
            if (lastColumn == 0)
            {
                resultado.Errores.Add("El archivo Excel está vacío.");
                return (null, null, null, null, null);
            }

            var headers = new List<(string Texto, int Indice)>();
            for (int c = 1; c <= lastColumn; c++)
            {
                var texto = CeldaATexto(hoja.Cell(1, c));
                if (!string.IsNullOrEmpty(texto))
                    headers.Add((texto, c));
            }

            int? idxCR = null;
            int? idxDescripcion = null;
            int? idxEstacion = null;
            int? idxInicial = null;
            int? idxFinal = null;
            int mesInicial = 0, añoInicial = 0, mesFinal = 0, añoFinal = 0;

            foreach (var h in headers)
            {
                var normalizado = NormalizarEncabezado(h.Texto);

                if (idxCR == null && normalizado.Equals("CR", StringComparison.OrdinalIgnoreCase))
                {
                    idxCR = h.Indice;
                    continue;
                }

                if (idxDescripcion == null && normalizado.Equals("DESCRIPCION", StringComparison.OrdinalIgnoreCase))
                {
                    idxDescripcion = h.Indice;
                    continue;
                }

                if (idxEstacion == null && normalizado.Equals("ESTACION", StringComparison.OrdinalIgnoreCase))
                {
                    idxEstacion = h.Indice;
                    continue;
                }

                var parsed = CargasManualesLogic.ParsearNombreColumna(h.Texto);
                if (parsed == null)
                    continue;

                if (parsed.Value.Tipo == "Inicial" && idxInicial == null)
                {
                    idxInicial = h.Indice;
                    mesInicial = parsed.Value.Mes;
                    añoInicial = parsed.Value.Año;
                }
                else if (parsed.Value.Tipo == "Final" && idxFinal == null)
                {
                    idxFinal = h.Indice;
                    mesFinal = parsed.Value.Mes;
                    añoFinal = parsed.Value.Año;
                }
            }

            if (idxCR == null)
                resultado.Errores.Add("Falta la columna requerida: CR.");
            if (idxDescripcion == null)
                resultado.Errores.Add("Falta la columna requerida: Descripcion.");
            if (idxInicial == null && idxFinal == null)
                resultado.Errores.Add("No se detectó ninguna columna 'Inicial [Mes] [Año]' ni 'Final [Mes] [Año]'.");

            if (resultado.Errores.Any())
                return (idxCR, idxDescripcion, idxEstacion, idxInicial, idxFinal);

            if (idxInicial != null)
            {
                mes = mesInicial;
                año = añoInicial;
            }
            else
            {
                mes = mesFinal;
                año = añoFinal;
            }

            if (idxInicial != null && idxFinal != null && (mesInicial != mesFinal || añoInicial != añoFinal))
            {
                resultado.Advertencias.Add(
                    "Las columnas Inicial y Final corresponden a períodos distintos; se usará el período de la columna Inicial.");
            }

            return (idxCR, idxDescripcion, idxEstacion, idxInicial, idxFinal);
        }

        private List<FilaCargaManualDTO> LeerFilas(
            IXLWorksheet hoja,
            int idxCR,
            int idxDescripcion,
            int? idxEstacion,
            int? idxInicial,
            int? idxFinal)
        {
            var filas = new List<FilaCargaManualDTO>();

            int lastRow = hoja.LastRowUsed()?.RowNumber() ?? 1;

            for (int r = 2; r <= lastRow; r++)
            {
                var row = hoja.Row(r);

                string cr = CeldaATexto(row.Cell(idxCR));
                string descripcion = CeldaATexto(row.Cell(idxDescripcion));
                string estacion = idxEstacion.HasValue ? CeldaATexto(row.Cell(idxEstacion.Value)) : string.Empty;
                decimal? inicial = idxInicial.HasValue ? CargasManualesLogic.ParsearDecimal(CeldaATexto(row.Cell(idxInicial.Value))) : null;
                decimal? final = idxFinal.HasValue ? CargasManualesLogic.ParsearDecimal(CeldaATexto(row.Cell(idxFinal.Value))) : null;

                if (string.IsNullOrEmpty(cr) && string.IsNullOrEmpty(descripcion) && string.IsNullOrEmpty(estacion) &&
                    !inicial.HasValue && !final.HasValue)
                {
                    continue;
                }

                filas.Add(new FilaCargaManualDTO
                {
                    CR = cr,
                    Estacion = estacion,
                    Descripcion = descripcion,
                    Inicial = inicial,
                    Final = final
                });
            }

            return filas;
        }

        // ----- Helpers -----

        private static string NormalizarEncabezado(string nombre)
        {
            if (string.IsNullOrEmpty(nombre))
                return string.Empty;

            var s = nombre.Trim();
            s = Regex.Replace(s, @"[\s_]", string.Empty);
            s = s.Normalize(NormalizationForm.FormD);
            s = Regex.Replace(s, @"\p{Mn}", string.Empty);
            return s;
        }

        private static string CeldaATexto(IXLCell celda)
        {
            var valor = celda.Value;

            if (valor.IsNumber)
            {
                double numero = valor.GetNumber();
                if (double.IsNaN(numero) || double.IsInfinity(numero))
                    return string.Empty;

                if (numero == Math.Truncate(numero))
                    return numero.ToString("0", CultureInfo.InvariantCulture);

                return numero.ToString(CultureInfo.InvariantCulture);
            }

            if (valor.IsText)
                return celda.GetString()?.Trim() ?? string.Empty;

            return celda.GetFormattedString()?.Trim() ?? string.Empty;
        }

        private static string SqlText(string? s)
            => s is null ? "NULL" : $"'{s.Replace("'", "''")}'";

        private static string SqlDecimal(decimal d)
            => d.ToString(CultureInfo.InvariantCulture);

        // Formatea un registro como tupla de valores del INSERT, siguiendo el
        // formato del script manual: ('StationId',TankId,'CR',ProductId,'Producto',valor,'ReportPeriod',IsMonthly,Day,'OXXOGASTI',GETDATE(),NULL,NULL)
        private static string FormatearValor(MedicionManualDTO m)
        {
            return $"('{m.StationId}',{m.TankId},{SqlText(m.CR)},{m.ProductId},{SqlText(m.ProductName)},{SqlDecimal(m.FinalManualMeasurement)},{SqlText(m.ReportPeriod)},{m.IsMonthlyPeriod},{m.Day},{SqlText(CreatedByDefault)},GETDATE(),NULL,NULL)";
        }

        private static string ObtenerNombreMes(List<MedicionManualDTO> mediciones)
        {
            if (mediciones == null || mediciones.Count == 0)
                return string.Empty;

            string rp = mediciones[0].ReportPeriod ?? string.Empty;
            if (rp.Length >= 2 && int.TryParse(rp.Substring(0, 2), out int mes) && mes >= 1 && mes <= 12)
                return CargasManualesLogic.NombresMes[mes - 1];

            return string.Empty;
        }

        private class ResultadoTransformacion
        {
            public List<MedicionManualDTO> Mediciones { get; } = new();
            public List<string> Errores { get; } = new();
            public List<string> Advertencias { get; } = new();
            public int ConDuplicacion { get; set; }
        }

        private class EstacionRow
        {
            public string CR { get; set; } = string.Empty;
            public int IdEstacion { get; set; }
        }

        private class TanqueRow
        {
            public string Producto { get; set; } = string.Empty;
            public int TanqueId { get; set; }
        }
    }
}
