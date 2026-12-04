using MySqlConnector;

namespace BibliotecaV2.Infrastructure.Data;

internal static class MySqlPosSchema
{
    internal const string IndiceReferenciaPago = "uq_comprobantes_pos_medio_referencia";

    private static readonly string[] TablasBase =
    [
        """
        CREATE TABLE IF NOT EXISTS libros (
            id INT AUTO_INCREMENT PRIMARY KEY,
            titulo VARCHAR(255) NOT NULL,
            autor VARCHAR(255) NOT NULL,
            unidades INT NOT NULL DEFAULT 0,
            fecha_ingreso DATETIME NOT NULL
        ) ENGINE=InnoDB
        """,
        """
        CREATE TABLE IF NOT EXISTS usuarios (
            nombre VARCHAR(100) PRIMARY KEY,
            password_hash VARCHAR(255) NOT NULL,
            rol INT NOT NULL DEFAULT 0,
            fecha_registro DATETIME NOT NULL
        ) ENGINE=InnoDB
        """,
        """
        CREATE TABLE IF NOT EXISTS prestamos (
            id CHAR(36) PRIMARY KEY,
            libro_id INT NOT NULL,
            usuario_nombre VARCHAR(100) NOT NULL,
            fecha_prestamo DATETIME NOT NULL,
            fecha_limite DATETIME NOT NULL,
            fecha_devolucion DATETIME NULL,
            estado INT NOT NULL DEFAULT 0,
            CONSTRAINT fk_prestamo_libro FOREIGN KEY (libro_id) REFERENCES libros(id),
            CONSTRAINT fk_prestamo_usuario FOREIGN KEY (usuario_nombre) REFERENCES usuarios(nombre)
        ) ENGINE=InnoDB
        """
    ];

    private static readonly string[] TablasPos =
    [
        """
        CREATE TABLE IF NOT EXISTS libros_pos (
            libro_id INT PRIMARY KEY,
            isbn VARCHAR(32) NULL,
            precio_venta DECIMAL(15,2) NOT NULL,
            precio_prestamo DECIMAL(15,2) NOT NULL,
            CONSTRAINT fk_libros_pos_libro FOREIGN KEY (libro_id) REFERENCES libros(id)
        ) ENGINE=InnoDB
        """,
        """
        CREATE TABLE IF NOT EXISTS lectores_pos (
            documento VARCHAR(40) PRIMARY KEY,
            nombre VARCHAR(150) NOT NULL
        ) ENGINE=InnoDB
        """,
        """
        CREATE TABLE IF NOT EXISTS prestamos_pos (
            prestamo_id CHAR(36) PRIMARY KEY,
            lector_documento VARCHAR(40) NULL,
            lector_nombre VARCHAR(150) NULL,
            tarifa DECIMAL(15,2) NOT NULL DEFAULT 0,
            metodo_pago INT NULL,
            multa DECIMAL(15,2) NOT NULL DEFAULT 0,
            INDEX ix_prestamos_pos_lector (lector_documento),
            CONSTRAINT fk_prestamos_pos_prestamo FOREIGN KEY (prestamo_id) REFERENCES prestamos(id),
            CONSTRAINT fk_prestamos_pos_lector FOREIGN KEY (lector_documento) REFERENCES lectores_pos(documento)
        ) ENGINE=InnoDB
        """,
        $"""
        CREATE TABLE IF NOT EXISTS comprobantes_pos (
            id CHAR(36) PRIMARY KEY,
            fecha DATETIME(6) NOT NULL,
            concepto VARCHAR(30) NOT NULL,
            total DECIMAL(15,2) NOT NULL,
            metodo_pago INT NULL,
            referencia VARCHAR(100) NULL,
            operador VARCHAR(100) NOT NULL,
            detalle TEXT NOT NULL,
            prestamo_id CHAR(36) NULL,
            fecha_limite DATETIME NULL,
            INDEX ix_comprobantes_pos_fecha (fecha),
            UNIQUE KEY {IndiceReferenciaPago} (metodo_pago, referencia),
            CONSTRAINT fk_comprobantes_pos_prestamo FOREIGN KEY (prestamo_id) REFERENCES prestamos_pos(prestamo_id)
        ) ENGINE=InnoDB
        """,
        """
        CREATE TABLE IF NOT EXISTS lineas_venta_pos (
            comprobante_id CHAR(36) NOT NULL,
            libro_id INT NOT NULL,
            cantidad INT NOT NULL,
            precio_unitario DECIMAL(15,2) NOT NULL,
            PRIMARY KEY (comprobante_id, libro_id),
            CONSTRAINT fk_lineas_venta_pos_venta FOREIGN KEY (comprobante_id) REFERENCES comprobantes_pos(id),
            CONSTRAINT fk_lineas_venta_pos_libro FOREIGN KEY (libro_id) REFERENCES libros(id)
        ) ENGINE=InnoDB
        """
    ];

    public static void Inicializar(MySqlConnection conexion)
    {
        CrearTablas(conexion, TablasBase);

        using var consultaMotor = new MySqlCommand("""
            SELECT COUNT(*)
            FROM information_schema.TABLES
            WHERE TABLE_SCHEMA = DATABASE()
                AND TABLE_NAME IN ('libros', 'usuarios', 'prestamos')
                AND ENGINE = 'InnoDB'
            """, conexion);
        if (Convert.ToInt32(consultaMotor.ExecuteScalar()) != TablasBase.Length)
            throw new InvalidOperationException("Las tablas de la biblioteca deben usar InnoDB para registrar operaciones de caja.");

        CrearTablas(conexion, TablasPos);
        AsegurarIndiceReferenciaPago(conexion);
    }

    private static void AsegurarIndiceReferenciaPago(MySqlConnection conexion)
    {
        using var consulta = new MySqlCommand("""
            SELECT COUNT(*) = 2 AND COALESCE(SUM(CASE
                WHEN NON_UNIQUE = 0 AND SUB_PART IS NULL AND
                    ((SEQ_IN_INDEX = 1 AND COLUMN_NAME = 'metodo_pago')
                        OR (SEQ_IN_INDEX = 2 AND COLUMN_NAME = 'referencia'))
                THEN 1 ELSE 0 END), 0) = 2
            FROM information_schema.STATISTICS
            WHERE TABLE_SCHEMA = DATABASE() AND TABLE_NAME = 'comprobantes_pos'
                AND INDEX_NAME = @indice
            """, conexion);
        consulta.Parameters.AddWithValue("@indice", IndiceReferenciaPago);
        if (Convert.ToBoolean(consulta.ExecuteScalar()))
            return;

        using var migracion = new MySqlCommand($"""
            ALTER TABLE comprobantes_pos ADD UNIQUE KEY {IndiceReferenciaPago} (metodo_pago, referencia)
            """, conexion);
        try
        {
            migracion.ExecuteNonQuery();
        }
        catch (MySqlException ex) when (ex.ErrorCode == MySqlErrorCode.DuplicateKeyName)
        {
            // Otra instancia completó la actualización mientras esta esperaba el bloqueo de la tabla.
            if (!Convert.ToBoolean(consulta.ExecuteScalar()))
                throw;
        }
        catch (MySqlException ex) when (ex.ErrorCode == MySqlErrorCode.DuplicateKeyEntry)
        {
            throw new InvalidOperationException("Hay comprobantes duplicados por método y referencia de pago. Revisa el historial antes de continuar.", ex);
        }
    }

    private static void CrearTablas(MySqlConnection conexion, IEnumerable<string> sentencias)
    {
        foreach (var sentencia in sentencias)
        {
            using var comando = new MySqlCommand(sentencia, conexion);
            comando.ExecuteNonQuery();
        }
    }
}
