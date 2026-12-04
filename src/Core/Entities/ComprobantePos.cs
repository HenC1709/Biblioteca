using BibliotecaV2.Core.Enums;

namespace BibliotecaV2.Core.Entities;

public sealed record ComprobantePos(
    Guid Id,
    DateTime Fecha,
    string Concepto,
    decimal Total,
    MetodoPago? Metodo,
    string? Referencia,
    string Operador,
    string Detalle,
    DateTime? FechaLimite = null,
    Guid? PrestamoId = null);
