using System.Data;
using System.Globalization;
using BibliotecaV2.Application.Services;
using BibliotecaV2.Core.Entities;
using BibliotecaV2.Core.Enums;
using BibliotecaV2.Core.Exceptions;
using BibliotecaV2.Infrastructure.Data;
using MySqlConnector;

namespace BibliotecaV2.Infrastructure.Repositories;

internal sealed class MySqlPosRepository(string cadenaConexion)
{
    private const string ConsultaLibros = """
        SELECT l.id, l.titulo, l.autor, l.unidades, l.fecha_ingreso, pos.isbn,
            COALESCE(pos.precio_venta, @precioVentaInicial) AS precio_venta,
            COALESCE(pos.precio_prestamo, @precioPrestamoInicial) AS precio_prestamo
        FROM libros l
        LEFT JOIN libros_pos pos ON pos.libro_id = l.id
        """;

    private static readonly CultureInfo CulturaPos = CultureInfo.GetCultureInfo("es-CO");

    public void Inicializar()
    {
        using var conexion = AbrirConexion();
        MySqlPosSchema.Inicializar(conexion);
    }

    public List<Libro> ObtenerLibros()
    {
        using var conexion = AbrirConexion();
        using var comando = ConsultaCatalogo(conexion, null, ConsultaLibros + " ORDER BY l.titulo, l.id");
        using var lector = comando.ExecuteReader();
        var libros = new List<Libro>();
        while (lector.Read())
            libros.Add(MapearLibro(lector));
        return libros;
    }

    public void GuardarLibro(Libro libro, string titulo, string autor, string? isbn)
    {
        using var conexion = AbrirConexion();
        using var transaccion = conexion.BeginTransaction(IsolationLevel.ReadCommitted);

        int id = libro.Id;
        if (id == 0)
        {
            using var alta = CrearComando(conexion, transaccion, """
                INSERT INTO libros (titulo, autor, unidades, fecha_ingreso)
                VALUES (@titulo, @autor, @unidades, @fecha)
                """, ("@titulo", titulo), ("@autor", autor), ("@unidades", libro.Unidades), ("@fecha", DateTime.Now));
            alta.ExecuteNonQuery();
            id = checked((int)alta.LastInsertedId);
        }
        else
        {
            BloquearLibro(conexion, transaccion, id);
            Ejecutar(conexion, transaccion, """
                UPDATE libros SET titulo = @titulo, autor = @autor WHERE id = @id
                """, ("@titulo", titulo), ("@autor", autor), ("@id", id));
        }

        Ejecutar(conexion, transaccion, """
            INSERT INTO libros_pos (libro_id, isbn, precio_venta, precio_prestamo)
            VALUES (@id, @isbn, @venta, @prestamo)
            ON DUPLICATE KEY UPDATE isbn = @isbn, precio_venta = @venta, precio_prestamo = @prestamo
            """, ("@id", id), ("@isbn", isbn), ("@venta", libro.PrecioVenta), ("@prestamo", libro.PrecioPrestamo));

        transaccion.Commit();
        libro.Id = id;
    }

    public ComprobantePos Vender(IReadOnlyList<LineaVenta> lineas, MetodoPago metodo, string? referencia, string operador)
    {
        using var conexion = AbrirConexion();
        using var transaccion = conexion.BeginTransaction(IsolationLevel.ReadCommitted);
        var detalles = new List<string>(lineas.Count);
        decimal total = 0m;

        // El servicio entrega todas las líneas por ID para que las ventas bloqueen los libros en el mismo orden.
        foreach (var linea in lineas)
        {
            var libro = BloquearLibro(conexion, transaccion, linea.LibroId);
            if (libro.Unidades < linea.Cantidad)
                throw new StockInsuficienteException(libro.Titulo);
            if (libro.PrecioVenta != linea.PrecioUnitario)
                throw new InvalidOperationException($"El precio de «{libro.Titulo}» cambió. Actualiza el carrito antes de cobrar.");

            total += libro.PrecioVenta * linea.Cantidad;
            PosService.ValidarImporte(total);
            CambiarStock(conexion, transaccion, libro.Id, -linea.Cantidad);
            detalles.Add($"{linea.Cantidad} × {libro.Titulo} ({libro.PrecioVenta.ToString("N2", CulturaPos)} COP c/u)");
        }

        var comprobante = new ComprobantePos(Guid.NewGuid(), DateTime.Now, "Venta", total, metodo, referencia,
            operador, string.Join(Environment.NewLine, detalles));
        GuardarComprobante(conexion, transaccion, comprobante);

        foreach (var linea in lineas)
        {
            Ejecutar(conexion, transaccion, """
                INSERT INTO lineas_venta_pos (comprobante_id, libro_id, cantidad, precio_unitario)
                VALUES (@venta, @libro, @cantidad, @precio)
                """, ("@venta", comprobante.Id.ToString()), ("@libro", linea.LibroId),
                ("@cantidad", linea.Cantidad), ("@precio", linea.PrecioUnitario));
        }

        transaccion.Commit();
        return comprobante;
    }

    public ComprobantePos Prestar(int libroId, string lectorDocumento, string lectorNombre, int dias,
        MetodoPago metodo, string? referencia, string operador, decimal? precioEsperado)
    {
        using var conexion = AbrirConexion();
        using var transaccion = conexion.BeginTransaction(IsolationLevel.ReadCommitted);

        // El upsert serializa préstamos del mismo lector aunque solicite libros distintos.
        Ejecutar(conexion, transaccion, """
            INSERT INTO lectores_pos (documento, nombre) VALUES (@documento, @nombre)
            ON DUPLICATE KEY UPDATE nombre = @nombre
            """, ("@documento", lectorDocumento), ("@nombre", lectorNombre));

        using var activos = CrearComando(conexion, transaccion, """
            SELECT COUNT(*)
            FROM prestamos_pos pos JOIN prestamos p ON p.id = pos.prestamo_id
            WHERE pos.lector_documento = @documento AND p.estado IN (@activo, @vencido)
                AND p.fecha_devolucion IS NULL
            """, ("@documento", lectorDocumento), ("@activo", (int)EstadoPrestamo.Activo),
            ("@vencido", (int)EstadoPrestamo.Vencido));
        if (Convert.ToInt32(activos.ExecuteScalar()) >= PosService.LimitePrestamosActivos)
            throw new LimitePrestamosException(PosService.LimitePrestamosActivos);

        var libro = BloquearLibro(conexion, transaccion, libroId);
        if (libro.Unidades < 1)
            throw new StockInsuficienteException(libro.Titulo);
        if (precioEsperado is decimal precio && precio != libro.PrecioPrestamo)
            throw new InvalidOperationException($"La tarifa de «{libro.Titulo}» cambió. Actualiza el catálogo antes de cobrar.");

        Guid id = Guid.NewGuid();
        DateTime ahora = DateTime.Now;
        DateTime fecha = ahora.AddTicks(-(ahora.Ticks % TimeSpan.TicksPerSecond));
        DateTime limite = fecha.AddDays(dias);
        Ejecutar(conexion, transaccion, """
            INSERT INTO prestamos (id, libro_id, usuario_nombre, fecha_prestamo, fecha_limite, estado)
            VALUES (@id, @libroId, @operador, @fecha, @limite, @estado)
            """, ("@id", id.ToString()), ("@libroId", libroId), ("@operador", operador), ("@fecha", fecha),
            ("@limite", limite), ("@estado", (int)EstadoPrestamo.Activo));
        Ejecutar(conexion, transaccion, """
            INSERT INTO prestamos_pos (prestamo_id, lector_documento, lector_nombre, tarifa, metodo_pago)
            VALUES (@id, @documento, @nombre, @tarifa, @metodo)
            """, ("@id", id.ToString()), ("@documento", lectorDocumento), ("@nombre", lectorNombre),
            ("@tarifa", libro.PrecioPrestamo), ("@metodo", (int)metodo));
        CambiarStock(conexion, transaccion, libroId, -1);

        var comprobante = new ComprobantePos(Guid.NewGuid(), ahora, "Préstamo", libro.PrecioPrestamo,
            metodo, referencia, operador, $"{libro.Titulo} · {lectorNombre} ({lectorDocumento})", limite, id);
        GuardarComprobante(conexion, transaccion, comprobante);
        transaccion.Commit();
        return comprobante;
    }

    public List<Prestamo> ObtenerPrestamos()
    {
        using var conexion = AbrirConexion();
        using var consulta = CrearComando(conexion, null, """
            SELECT p.id, p.libro_id, p.usuario_nombre, p.fecha_prestamo, p.fecha_limite, p.fecha_devolucion, p.estado,
                l.titulo, pos.lector_documento, COALESCE(pos.lector_nombre, p.usuario_nombre) AS lector_nombre,
                COALESCE(pos.tarifa, 0) AS tarifa, pos.metodo_pago, COALESCE(pos.multa, 0) AS multa
            FROM prestamos p JOIN libros l ON l.id = p.libro_id
            LEFT JOIN prestamos_pos pos ON pos.prestamo_id = p.id
            ORDER BY p.fecha_prestamo DESC, p.id
            """);
        using var lector = consulta.ExecuteReader();
        var prestamos = new List<Prestamo>();
        while (lector.Read())
        {
            prestamos.Add(new Prestamo
            {
                Id = lector.GetGuid("id"),
                LibroId = lector.GetInt32("libro_id"),
                UsuarioNombre = lector.GetString("usuario_nombre"),
                FechaPrestamo = lector.GetDateTime("fecha_prestamo"),
                FechaLimite = lector.GetDateTime("fecha_limite"),
                FechaDevolucion = LeerFechaOpcional(lector, "fecha_devolucion"),
                Estado = (EstadoPrestamo)lector.GetInt32("estado"),
                TituloLibro = lector.GetString("titulo"),
                LectorDocumento = LeerTextoOpcional(lector, "lector_documento"),
                LectorNombre = lector.GetString("lector_nombre"),
                Tarifa = lector.GetDecimal("tarifa"),
                Metodo = LeerMetodo(lector),
                Multa = lector.GetDecimal("multa")
            });
        }
        return prestamos;
    }

    public ComprobantePos Devolver(Guid id, string operador)
    {
        using var conexion = AbrirConexion();
        using var transaccion = conexion.BeginTransaction(IsolationLevel.ReadCommitted);
        using var buscar = CrearComando(conexion, transaccion, "SELECT libro_id FROM prestamos WHERE id = @id", ("@id", id.ToString()));
        if (buscar.ExecuteScalar() is not int libroId)
            throw new InvalidOperationException("No se encontró el préstamo seleccionado.");

        var libro = BloquearLibro(conexion, transaccion, libroId);
        DateTime limite;
        string lectorNombre;
        using (var consulta = CrearComando(conexion, transaccion, """
            SELECT p.fecha_limite, p.fecha_devolucion, p.estado,
                COALESCE((SELECT lector_nombre FROM prestamos_pos WHERE prestamo_id = p.id), p.usuario_nombre) AS lector_nombre
            FROM prestamos p WHERE p.id = @id FOR UPDATE
            """, ("@id", id.ToString())))
        using (var lector = consulta.ExecuteReader())
        {
            if (!lector.Read() || LeerFechaOpcional(lector, "fecha_devolucion") is not null ||
                (EstadoPrestamo)lector.GetInt32("estado") is not (EstadoPrestamo.Activo or EstadoPrestamo.Vencido))
                throw new InvalidOperationException("Este préstamo ya no está activo.");
            limite = lector.GetDateTime("fecha_limite");
            lectorNombre = lector.GetString("lector_nombre");
        }

        DateTime fecha = DateTime.Now;
        decimal multa = PosService.CalcularMulta(limite, fecha);
        var estado = multa > 0 ? EstadoPrestamo.ConMulta : EstadoPrestamo.Devuelto;
        Ejecutar(conexion, transaccion, """
            UPDATE prestamos SET estado = @estado, fecha_devolucion = @fecha WHERE id = @id
            """, ("@estado", (int)estado), ("@fecha", fecha), ("@id", id.ToString()));
        Ejecutar(conexion, transaccion, """
            INSERT INTO prestamos_pos (prestamo_id, multa) VALUES (@id, @multa)
            ON DUPLICATE KEY UPDATE multa = @multa
            """, ("@id", id.ToString()), ("@multa", multa));
        CambiarStock(conexion, transaccion, libroId, 1);

        string detalle = $"{libro.Titulo} · {lectorNombre}";
        if (multa > 0)
            detalle += $" · Multa pendiente: {multa.ToString("N2", CulturaPos)} COP";

        var comprobante = new ComprobantePos(Guid.NewGuid(), fecha, "Devolución", multa, null, null, operador, detalle, limite, id);
        GuardarComprobante(conexion, transaccion, comprobante);
        transaccion.Commit();
        return comprobante;
    }

    public List<ComprobantePos> ObtenerVentas() => LeerComprobantes("Venta");

    public List<ComprobantePos> ObtenerComprobantes() => LeerComprobantes(null);

    private List<ComprobantePos> LeerComprobantes(string? concepto)
    {
        using var conexion = AbrirConexion();
        using var consulta = CrearComando(conexion, null, """
            SELECT id, fecha, concepto, total, metodo_pago, referencia, operador, detalle, fecha_limite, prestamo_id
            FROM comprobantes_pos WHERE @concepto IS NULL OR concepto = @concepto
            ORDER BY fecha DESC, id
            """, ("@concepto", concepto));
        using var lector = consulta.ExecuteReader();
        var comprobantes = new List<ComprobantePos>();
        while (lector.Read())
        {
            comprobantes.Add(new ComprobantePos(lector.GetGuid("id"), lector.GetDateTime("fecha"),
                lector.GetString("concepto"), lector.GetDecimal("total"), LeerMetodo(lector),
                LeerTextoOpcional(lector, "referencia"), lector.GetString("operador"), lector.GetString("detalle"),
                LeerFechaOpcional(lector, "fecha_limite"), lector.IsDBNull("prestamo_id") ? null : lector.GetGuid("prestamo_id")));
        }
        return comprobantes;
    }

    private static void GuardarComprobante(MySqlConnection conexion, MySqlTransaction transaccion, ComprobantePos comprobante)
    {
        try
        {
            Ejecutar(conexion, transaccion, """
                INSERT INTO comprobantes_pos (id, fecha, concepto, total, metodo_pago, referencia, operador, detalle, prestamo_id, fecha_limite)
                VALUES (@id, @fecha, @concepto, @total, @metodo, @referencia, @operador, @detalle, @prestamo, @limite)
                """, ("@id", comprobante.Id.ToString()), ("@fecha", comprobante.Fecha), ("@concepto", comprobante.Concepto),
                ("@total", comprobante.Total), ("@metodo", (int?)comprobante.Metodo), ("@referencia", comprobante.Referencia),
                ("@operador", comprobante.Operador), ("@detalle", comprobante.Detalle), ("@prestamo", comprobante.PrestamoId?.ToString()),
                ("@limite", comprobante.FechaLimite));
        }
        catch (MySqlException ex) when (ex.ErrorCode == MySqlErrorCode.DuplicateKeyEntry && comprobante.Referencia is not null &&
            ex.Message.Contains(MySqlPosSchema.IndiceReferenciaPago, StringComparison.Ordinal))
        {
            throw new InvalidOperationException("Esta referencia ya se registró para el método de pago seleccionado.", ex);
        }
    }

    private static Libro BloquearLibro(MySqlConnection conexion, MySqlTransaction transaccion, int id)
    {
        using var comando = ConsultaCatalogo(conexion, transaccion, ConsultaLibros + " WHERE l.id = @id FOR UPDATE");
        comando.Parameters.AddWithValue("@id", id);
        using var lector = comando.ExecuteReader();
        return lector.Read() ? MapearLibro(lector) : throw new LibroNoEncontradoException(id);
    }

    private static Libro MapearLibro(MySqlDataReader lector)
    {
        return new Libro
        {
            Id = lector.GetInt32("id"),
            Titulo = lector.GetString("titulo"),
            Autor = lector.GetString("autor"),
            Unidades = lector.GetInt32("unidades"),
            FechaIngreso = lector.GetDateTime("fecha_ingreso"),
            Isbn = LeerTextoOpcional(lector, "isbn"),
            PrecioVenta = lector.GetDecimal("precio_venta"),
            PrecioPrestamo = lector.GetDecimal("precio_prestamo")
        };
    }

    private static MySqlCommand ConsultaCatalogo(MySqlConnection conexion, MySqlTransaction? transaccion, string sql)
    {
        return CrearComando(conexion, transaccion, sql, ("@precioVentaInicial", Libro.PrecioVentaInicial),
            ("@precioPrestamoInicial", Libro.PrecioPrestamoInicial));
    }

    private MySqlConnection AbrirConexion()
    {
        var conexion = new MySqlConnection(cadenaConexion);
        try
        {
            conexion.Open();
            return conexion;
        }
        catch
        {
            conexion.Dispose();
            throw;
        }
    }

    private static void CambiarStock(MySqlConnection conexion, MySqlTransaction transaccion, int libroId, int cantidad)
    {
        Ejecutar(conexion, transaccion, "UPDATE libros SET unidades = unidades + @cantidad WHERE id = @id",
            ("@cantidad", cantidad), ("@id", libroId));
    }

    private static void Ejecutar(MySqlConnection conexion, MySqlTransaction transaccion, string sql, params (string Nombre, object? Valor)[] parametros)
    {
        using var comando = CrearComando(conexion, transaccion, sql, parametros);
        comando.ExecuteNonQuery();
    }

    private static MySqlCommand CrearComando(MySqlConnection conexion, MySqlTransaction? transaccion, string sql, params (string Nombre, object? Valor)[] parametros)
    {
        var comando = new MySqlCommand(sql, conexion, transaccion);
        foreach (var (nombre, valor) in parametros)
            comando.Parameters.AddWithValue(nombre, valor ?? DBNull.Value);
        return comando;
    }

    private static DateTime? LeerFechaOpcional(MySqlDataReader lector, string campo)
    {
        return lector.IsDBNull(campo) ? null : lector.GetDateTime(campo);
    }

    private static string? LeerTextoOpcional(MySqlDataReader lector, string campo)
    {
        return lector.IsDBNull(campo) ? null : lector.GetString(campo);
    }

    private static MetodoPago? LeerMetodo(MySqlDataReader lector)
    {
        return lector.IsDBNull("metodo_pago") ? null : (MetodoPago)lector.GetInt32("metodo_pago");
    }
}
