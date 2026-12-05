using Facturacion.Infrastructure.Ubl;

namespace Facturacion.UnitTests;

public class MontoEnLetrasTests
{
    [Theory]
    [InlineData(0, "CERO CON 00/100 SOLES")]
    [InlineData(1, "UNO CON 00/100 SOLES")]
    [InlineData(16, "DIECISEIS CON 00/100 SOLES")]
    [InlineData(21.5, "VEINTIUNO CON 50/100 SOLES")]
    [InlineData(45.07, "CUARENTA Y CINCO CON 07/100 SOLES")]
    [InlineData(100, "CIEN CON 00/100 SOLES")]
    [InlineData(118, "CIENTO DIECIOCHO CON 00/100 SOLES")]
    [InlineData(500, "QUINIENTOS CON 00/100 SOLES")]
    [InlineData(1000, "MIL CON 00/100 SOLES")]
    [InlineData(1001, "MIL UNO CON 00/100 SOLES")]
    [InlineData(21000, "VEINTIUN MIL CON 00/100 SOLES")]
    [InlineData(31000, "TREINTA Y UN MIL CON 00/100 SOLES")]
    [InlineData(100000, "CIEN MIL CON 00/100 SOLES")]
    [InlineData(1000000, "UN MILLON CON 00/100 SOLES")]
    [InlineData(2_345_678.9, "DOS MILLONES TRESCIENTOS CUARENTA Y CINCO MIL SEISCIENTOS SETENTA Y OCHO CON 90/100 SOLES")]
    public void Convierte_montos_a_letras(double monto, string esperado)
    {
        Assert.Equal(esperado, MontoEnLetras.Convertir((decimal)monto));
    }
}
