using System.Globalization;
using System.Text.RegularExpressions;
using MoneyFlow.DTOs;

namespace MoneyFlow.Utilities
{
    // Lógica pura de parseo y transformación para Cargas Manuales.
    // No depende de la base de datos, por lo que es 100% testeable de forma unitaria.
    public static class CargasManualesLogic
    {
        // Mapeo de nombres/abreviaturas de mes (español e inglés) a número de mes.
        public static readonly Dictionary<string, int> Meses =
            new(StringComparer.OrdinalIgnoreCase)
            {
                { "Enero", 1 }, { "Ene", 1 }, { "Jan", 1 }, { "January", 1 },
                { "Febrero", 2 }, { "Feb", 2 }, { "February", 2 },
                { "Marzo", 3 }, { "Mar", 3 }, { "March", 3 },
                { "Abril", 4 }, { "Abr", 4 }, { "Apr", 4 }, { "April", 4 },
                { "Mayo", 5 }, { "May", 5 },
                { "Junio", 6 }, { "Jun", 6 }, { "June", 6 },
                { "Julio", 7 }, { "Jul", 7 }, { "July", 7 },
                { "Agosto", 8 }, { "Ago", 8 }, { "Aug", 8 }, { "August", 8 },
                { "Septiembre", 9 }, { "Setiembre", 9 }, { "Sep", 9 }, { "Sept", 9 }, { "September", 9 },
                { "Octubre", 10 }, { "Oct", 10 }, { "October", 10 },
                { "Noviembre", 11 }, { "Nov", 11 }, { "November", 11 },
                { "Diciembre", 12 }, { "Dic", 12 }, { "Dec", 12 }, { "December", 12 }
            };

        // Mapeo fijo de producto -> (ProductId, TankId). El TankId se puede
        // sobrescribir con el valor de [dbo].[dim_tanques] si existe.
        // ProductId real: Magna=2, Premium=1, Diesel=9 (ver script manual).
        public static readonly Dictionary<string, (int ProductId, int TankId)> ProductosFijos =
            new(StringComparer.OrdinalIgnoreCase)
            {
                { "MAGNA", (2, 1) },
                { "PREMIUM", (1, 2) },
                { "DIESEL", (9, 3) }
            };

        private static readonly Dictionary<int, string> NombresProducto = new()
        {
            { 2, "Magna" },
            { 1, "Premium" },
            { 9, "Diesel" }
        };

        // Nombres de mes en mayúsculas, índice 0 = Enero (para el título del script).
        public static readonly string[] NombresMes =
        {
            "ENERO", "FEBRERO", "MARZO", "ABRIL", "MAYO", "JUNIO",
            "JULIO", "AGOSTO", "SEPTIEMBRE", "OCTUBRE", "NOVIEMBRE", "DICIEMBRE"
        };

        // Parsea un encabezado de columna tipo "Inicial Ago 2026" o "Final agosto 2026".
        // Devuelve (Tipo, Mes, Año) o null si no coincide con el patrón.
        public static (string Tipo, int Mes, int Año)? ParsearNombreColumna(string nombre)
        {
            if (string.IsNullOrWhiteSpace(nombre))
                return null;

            var match = Regex.Match(
                nombre.Trim(),
                @"^(Inicial|Final)\s+([A-Za-záéíóúñüÁÉÍÓÚÑÜ]+)\s+(\d{4})$",
                RegexOptions.IgnoreCase);

            if (!match.Success)
                return null;

            string tipo = match.Groups[1].Value;
            string mesNombre = match.Groups[2].Value;
            int año = int.Parse(match.Groups[3].Value, CultureInfo.InvariantCulture);

            if (!Meses.TryGetValue(mesNombre, out int mes))
                return null;

            string tipoNormalizado = tipo.Equals("Inicial", StringComparison.OrdinalIgnoreCase)
                ? "Inicial"
                : "Final";

            return (tipoNormalizado, mes, año);
        }

        // Genera el ReportPeriod en formato 'MMYYYY' preservando el cero a la izquierda.
        public static string GenerarReportPeriod(int mes, int año) => $"{mes:D2}{año}";

        // Normaliza el nombre del producto: "MAGNA (LT)" -> "MAGNA", "magna" -> "MAGNA".
        public static string NormalizarProducto(string descripcion)
        {
            if (string.IsNullOrWhiteSpace(descripcion))
                return string.Empty;

            var s = descripcion.ToUpperInvariant().Trim();
            s = Regex.Replace(s, @"\([^)]*\)", string.Empty);
            s = Regex.Replace(s, @"\s+", " ").Trim();
            return s;
        }

        // Resuelve ProductId, TankId y ProductName a partir de la descripción.
        public static (int ProductId, int TankId, string ProductName)? ResolverProducto(
            string descripcion,
            Dictionary<string, (int ProductId, int TankId)> mapaProductos)
        {
            var nombre = NormalizarProducto(descripcion);
            if (string.IsNullOrEmpty(nombre) || mapaProductos == null || !mapaProductos.TryGetValue(nombre, out var p))
                return null;

            string productName = NombresProducto.TryGetValue(p.ProductId, out var n) ? n : nombre;
            return (p.ProductId, p.TankId, productName);
        }

        // Aplica la regla de duplicación Inicial/Final y genera los registros resultantes.
        public static List<MedicionManualDTO> GenerarMediciones(
            FilaCargaManualDTO fila,
            int stationId,
            int tankId,
            int productId,
            string productName,
            string reportPeriod)
        {
            var resultado = new List<MedicionManualDTO>();

            if (fila.Inicial.HasValue)
            {
                resultado.Add(new MedicionManualDTO
                {
                    StationId = stationId,
                    TankId = tankId,
                    CR = fila.CR,
                    ProductId = productId,
                    ProductName = productName,
                    FinalManualMeasurement = fila.Inicial.Value,
                    ReportPeriod = reportPeriod,
                    IsMonthlyPeriod = 1,
                    Day = 0,
                    Estacion = fila.Estacion
                });
            }

            if (fila.Final.HasValue)
            {
                resultado.Add(new MedicionManualDTO
                {
                    StationId = stationId,
                    TankId = tankId,
                    CR = fila.CR,
                    ProductId = productId,
                    ProductName = productName,
                    FinalManualMeasurement = fila.Final.Value,
                    ReportPeriod = reportPeriod,
                    IsMonthlyPeriod = 0,
                    Day = 1,
                    Estacion = fila.Estacion
                });
            }

            return resultado;
        }

        // Normaliza un valor decimal proveniente del Excel.
        // Acepta "47116.32", "47116,32" (coma decimal), "22,427" (miles) y "1.234,56".
        public static decimal? ParsearDecimal(string texto)
        {
            if (string.IsNullOrWhiteSpace(texto))
                return null;

            var s = texto.Trim();

            bool tienePunto = s.Contains('.');
            bool tieneComa = s.Contains(',');

            if (!tienePunto && !tieneComa)
            {
                return decimal.TryParse(s, NumberStyles.Integer, CultureInfo.InvariantCulture, out var d) ? d : null;
            }

            if (tienePunto && tieneComa)
            {
                // El último separador es el decimal; el otro es separador de miles.
                if (s.LastIndexOf(',') > s.LastIndexOf('.'))
                {
                    var n = s.Replace(".", string.Empty).Replace(",", ".");
                    return decimal.TryParse(n, NumberStyles.Number, CultureInfo.InvariantCulture, out var d) ? d : null;
                }

                var sinComas = s.Replace(",", string.Empty);
                return decimal.TryParse(sinComas, NumberStyles.Number, CultureInfo.InvariantCulture, out var d2) ? d2 : null;
            }

            if (tieneComa)
            {
                // Solo comas: si la última coma va seguida de exactamente 3 dígitos,
                // se interpreta como separador de miles; en caso contrario, coma decimal.
                int idxComa = s.LastIndexOf(',');
                string despues = s.Substring(idxComa + 1);

                if (despues.Length == 3)
                {
                    var sinComas = s.Replace(",", string.Empty);
                    return decimal.TryParse(sinComas, NumberStyles.Integer, CultureInfo.InvariantCulture, out var d) ? d : null;
                }

                var conPunto = s.Replace(",", ".");
                return decimal.TryParse(conPunto, NumberStyles.Number, CultureInfo.InvariantCulture, out var d2) ? d2 : null;
            }

            // Solo punto decimal.
            return decimal.TryParse(s, NumberStyles.Number, CultureInfo.InvariantCulture, out var d3) ? d3 : null;
        }
    }
}
