using MoneyFlow.DTOs;
using MoneyFlow.Utilities;
using Xunit;

namespace MoneyFlow.Tests
{
    public class CargasManualesLogicTests
    {
        [Theory]
        [InlineData("Inicial Ago 2026", "Inicial", 8, 2026)]
        [InlineData("Final ago 2026", "Final", 8, 2026)]
        [InlineData("Inicial Agosto 2026", "Inicial", 8, 2026)]
        [InlineData("Final agosto 2026", "Final", 8, 2026)]
        [InlineData("Inicial Jan 2026", "Inicial", 1, 2026)]
        [InlineData("Final Aug 2026", "Final", 8, 2026)]
        [InlineData("Final SEP 2026", "Final", 9, 2026)]
        public void ParsearNombreColumna_ConPatronesValidos_ExtraeTipoMesAño(string nombre, string tipo, int mes, int año)
        {
            var resultado = CargasManualesLogic.ParsearNombreColumna(nombre);

            Assert.NotNull(resultado);
            Assert.Equal(tipo, resultado.Value.Tipo);
            Assert.Equal(mes, resultado.Value.Mes);
            Assert.Equal(año, resultado.Value.Año);
        }

        [Theory]
        [InlineData("")]
        [InlineData("   ")]
        [InlineData("Descripcion")]
        [InlineData("Inicial 2026")]
        [InlineData("Final Ago")]
        [InlineData("CR")]
        public void ParsearNombreColumna_ConPatronesInvalidos_DevuelveNull(string nombre)
        {
            Assert.Null(CargasManualesLogic.ParsearNombreColumna(nombre));
        }

        [Theory]
        [InlineData(8, 2026, "082026")]
        [InlineData(1, 2026, "012026")]
        [InlineData(12, 2025, "122025")]
        public void GenerarReportPeriod_PreservaCerosAIzquierda(int mes, int año, string esperado)
        {
            Assert.Equal(esperado, CargasManualesLogic.GenerarReportPeriod(mes, año));
        }

        [Theory]
        [InlineData("MAGNA (LT)", "MAGNA")]
        [InlineData("MAGNA", "MAGNA")]
        [InlineData("magna", "MAGNA")]
        [InlineData("PREMIUM (LT)", "PREMIUM")]
        [InlineData("DIESEL (LT)", "DIESEL")]
        [InlineData("diesel", "DIESEL")]
        public void NormalizarProducto_DevuelveNombreNormalizado(string entrada, string esperado)
        {
            Assert.Equal(esperado, CargasManualesLogic.NormalizarProducto(entrada));
        }

        [Fact]
        public void ResolverProducto_MagnaConVariante_DevuelveProducto2Tank1()
        {
            var mapa = new Dictionary<string, (int ProductId, int TankId)>(CargasManualesLogic.ProductosFijos);

            var resultado = CargasManualesLogic.ResolverProducto("MAGNA (LT)", mapa);

            Assert.NotNull(resultado);
            Assert.Equal(2, resultado.Value.ProductId);
            Assert.Equal(1, resultado.Value.TankId);
            Assert.Equal("Magna", resultado.Value.ProductName);
        }

        [Fact]
        public void ResolverProducto_ProductoDesconocido_DevuelveNull()
        {
            var mapa = new Dictionary<string, (int ProductId, int TankId)>(CargasManualesLogic.ProductosFijos);

            Assert.Null(CargasManualesLogic.ResolverProducto("GAS LP", mapa));
        }

        [Theory]
        [InlineData("PREMIUM (LT)", 1, 2, "Premium")]
        [InlineData("DIESEL (LT)", 9, 3, "Diesel")]
        [InlineData("MAGNA", 2, 1, "Magna")]
        public void ResolverProducto_DevuelveMapeoReal(string descripcion, int productId, int tankId, string productName)
        {
            var mapa = new Dictionary<string, (int ProductId, int TankId)>(CargasManualesLogic.ProductosFijos);

            var resultado = CargasManualesLogic.ResolverProducto(descripcion, mapa);

            Assert.NotNull(resultado);
            Assert.Equal(productId, resultado.Value.ProductId);
            Assert.Equal(tankId, resultado.Value.TankId);
            Assert.Equal(productName, resultado.Value.ProductName);
        }

        [Fact]
        public void GenerarMediciones_SoloInicial_GeneraUnRegistroMensual()
        {
            var fila = new FilaCargaManualDTO { CR = "55QXH", Inicial = 22427m };

            var resultado = CargasManualesLogic.GenerarMediciones(fila, 194, 1, 1, "MAGNA", "082026");

            Assert.Single(resultado);
            Assert.Equal(1, resultado[0].IsMonthlyPeriod);
            Assert.Equal(0, resultado[0].Day);
            Assert.Equal(22427m, resultado[0].FinalManualMeasurement);
        }

        [Fact]
        public void GenerarMediciones_SoloFinal_GeneraUnRegistroDiario()
        {
            var fila = new FilaCargaManualDTO { CR = "55BHV", Final = 21583m };

            var resultado = CargasManualesLogic.GenerarMediciones(fila, 200, 3, 3, "DIESEL", "082026");

            Assert.Single(resultado);
            Assert.Equal(0, resultado[0].IsMonthlyPeriod);
            Assert.Equal(1, resultado[0].Day);
            Assert.Equal(21583m, resultado[0].FinalManualMeasurement);
        }

        [Fact]
        public void GenerarMediciones_AmbosValores_GeneraDosRegistros()
        {
            var fila = new FilaCargaManualDTO { CR = "55RHN", Inicial = 30768m, Final = 30768m };

            var resultado = CargasManualesLogic.GenerarMediciones(fila, 195, 3, 3, "DIESEL", "082026");

            Assert.Equal(2, resultado.Count);
            Assert.Contains(resultado, r => r.IsMonthlyPeriod == 1 && r.Day == 0);
            Assert.Contains(resultado, r => r.IsMonthlyPeriod == 0 && r.Day == 1);
        }

        [Fact]
        public void GenerarMediciones_SinValores_NoGeneraRegistros()
        {
            var fila = new FilaCargaManualDTO { CR = "55RHN" };

            var resultado = CargasManualesLogic.GenerarMediciones(fila, 195, 3, 3, "DIESEL", "082026");

            Assert.Empty(resultado);
        }

        [Theory]
        [InlineData("47116.32", 47116.32)]
        [InlineData("47116,32", 47116.32)]
        [InlineData("22,427", 22427)]
        [InlineData("1.234,56", 1234.56)]
        [InlineData("22427", 22427)]
        public void ParsearDecimal_NormalizaValores(string texto, double esperadoDouble)
        {
            var esperado = (decimal)esperadoDouble;

            decimal? resultado = CargasManualesLogic.ParsearDecimal(texto);

            Assert.NotNull(resultado);
            Assert.Equal(esperado, resultado.Value);
        }

        [Fact]
        public void ParsearDecimal_ValorVacio_DevuelveNull()
        {
            Assert.Null(CargasManualesLogic.ParsearDecimal(""));
            Assert.Null(CargasManualesLogic.ParsearDecimal("   "));
        }
    }
}
