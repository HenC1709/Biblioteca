using BibliotecaV2.Application.Services;
using BibliotecaV2.Core.Entities;
using BibliotecaV2.Core.Enums;

namespace BibliotecaV2.Tests;

public sealed class PosServiceTests
{
    private readonly PosService _pos = new("Server=127.0.0.1;Port=1;Database=pruebas_unitarias;Connection Timeout=1");

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    [InlineData(31)]
    public void RechazaUnPlazoFueraDeUnoATreintaDias(int dias)
    {
        Assert.Throws<ArgumentException>(() => _pos.Prestar(1, "DOC", "Lector", dias, MetodoPago.Efectivo, null, "operador"));
    }

    [Theory]
    [InlineData(MetodoPago.Tarjeta)]
    [InlineData(MetodoPago.Addi)]
    [InlineData(MetodoPago.Sistecredito)]
    public void ExigeReferenciaParaVentasConCobrosExternos(MetodoPago metodo)
    {
        Assert.Throws<ArgumentException>(() => _pos.Vender([new LineaVenta(1, 1, 100m)], metodo, " ", "operador"));
    }

    [Fact]
    public void ExigeReferenciaParaUnPrestamoPorTransferencia()
    {
        Assert.Throws<ArgumentException>(() =>
            _pos.Prestar(1, "DOC", "Lector", 1, MetodoPago.Transferencia, null, "operador"));
    }

    [Fact]
    public void RechazaMetodosDePagoQueNoAplicanALaOperacion()
    {
        Assert.Throws<ArgumentException>(() =>
            _pos.Vender([new(1, 1, 100m)], MetodoPago.Transferencia, "referencia", "operador"));
        Assert.Throws<ArgumentException>(() =>
            _pos.Prestar(1, "DOC", "Lector", 1, MetodoPago.Tarjeta, "referencia", "operador"));
    }

    [Fact]
    public void RechazaCarritoVacioLibroRepetidoYCantidadInvalida()
    {
        Assert.Throws<ArgumentException>(() => _pos.Vender([], MetodoPago.Efectivo, null, "operador"));
        Assert.Throws<ArgumentException>(() => _pos.Vender([new(1, 1, 100m), new(1, 2, 100m)], MetodoPago.Efectivo, null, "operador"));
        Assert.Throws<ArgumentException>(() => _pos.Vender([new(1, 0, 100m)], MetodoPago.Efectivo, null, "operador"));
    }

    [Theory]
    [InlineData("-1")]
    [InlineData("12.345")]
    [InlineData("10000000000000")]
    public void RechazaMontosFueraDeRangoOPrecision(string texto)
    {
        decimal importe = decimal.Parse(texto, System.Globalization.CultureInfo.InvariantCulture);
        var libro = new Libro(0, "Título", "Autor", 1) { PrecioVenta = importe };

        Assert.Throws<ArgumentException>(() => _pos.GuardarLibro(libro));
        Assert.Throws<ArgumentException>(() => _pos.Vender([new(1, 1, importe)], MetodoPago.Efectivo, null, "operador"));
        Assert.Throws<ArgumentException>(() => _pos.Prestar(1, "DOC", "Lector", 1, MetodoPago.Efectivo, null, "operador", importe));
    }

    [Fact]
    public void RechazaTituloVacioStockNegativoYDevolucionSinIdentificador()
    {
        Assert.Throws<ArgumentException>(() => _pos.GuardarLibro(new Libro(0, " ", "Autor", 0)));
        Assert.Throws<ArgumentOutOfRangeException>(() => _pos.GuardarLibro(new Libro(0, "Título", "Autor", -1)));
        Assert.Throws<ArgumentException>(() => _pos.Devolver(Guid.Empty, "operador"));
    }

    [Theory]
    [InlineData(-1, 0)]
    [InlineData(23, 0)]
    [InlineData(24, 1000)]
    [InlineData(60, 2000)]
    public void CalculaMilPesosPorCadaDiaCompletoDeAtraso(int horas, int esperado)
    {
        var limite = new DateTime(2026, 1, 1, 12, 0, 0);

        Assert.Equal((decimal)esperado, PosService.CalcularMulta(limite, limite.AddHours(horas)));
    }

    [Theory]
    [InlineData("Server=198.51.100.1;Database=biblioteca_test_pos")]
    [InlineData("Server=localhost,198.51.100.1;Database=biblioteca_test_pos")]
    [InlineData("Server=localhost;Database=biblioteca_v2")]
    [InlineData("Server=localhost;Database=biblioteca_test_")]
    public void ElOptInRechazaServidoresNoLocalesYEsquemasFueraDePruebas(string cadena)
    {
        Assert.Throws<InvalidOperationException>(() => ConexionMySqlPrueba.Validar(cadena));
    }
}
