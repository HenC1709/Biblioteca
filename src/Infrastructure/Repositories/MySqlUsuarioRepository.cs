using BibliotecaV2.Core.Entities;
using BibliotecaV2.Core.Enums;
using BibliotecaV2.Core.Interfaces;
using MySqlConnector;

namespace BibliotecaV2.Infrastructure.Repositories
{
    public class MySqlUsuarioRepository : IPersonalRepository
    {
        private readonly string _connectionString;

        public MySqlUsuarioRepository(string connectionString)
        {
            _connectionString = connectionString;
        }

        public List<Usuario> ObtenerTodos()
        {
            var usuarios = new List<Usuario>();
            using var conn = new MySqlConnection(_connectionString);
            conn.Open();

            using var cmd = new MySqlCommand(
                "SELECT nombre, password_hash, rol, fecha_registro FROM usuarios", conn);
            using var reader = cmd.ExecuteReader();
            while (reader.Read())
            {
                usuarios.Add(new Usuario
                {
                    Nombre = reader.GetString("nombre"),
                    PasswordHash = reader.GetString("password_hash"),
                    Rol = (Rol)reader.GetInt32("rol"),
                    FechaRegistro = reader.GetDateTime("fecha_registro")
                });
            }
            return usuarios;
        }

        public Usuario? ObtenerPorNombre(string nombre)
        {
            using var conn = new MySqlConnection(_connectionString);
            conn.Open();

            using var cmd = new MySqlCommand(
                "SELECT nombre, password_hash, rol, fecha_registro FROM usuarios WHERE LOWER(nombre) = LOWER(@nombre)", conn);
            cmd.Parameters.AddWithValue("@nombre", nombre);

            using var reader = cmd.ExecuteReader();
            if (!reader.Read()) return null;

            return new Usuario
            {
                Nombre = reader.GetString("nombre"),
                PasswordHash = reader.GetString("password_hash"),
                Rol = (Rol)reader.GetInt32("rol"),
                FechaRegistro = reader.GetDateTime("fecha_registro")
            };
        }

        public void Guardar(List<Usuario> usuarios)
        {
            using var conn = new MySqlConnection(_connectionString);
            conn.Open();
            using var tx = conn.BeginTransaction();

            foreach (var u in usuarios)
            {
                using var cmd = new MySqlCommand(@"
                    INSERT INTO usuarios (nombre, password_hash, rol, fecha_registro)
                    VALUES (@nombre, @hash, @rol, @fecha)
                    ON DUPLICATE KEY UPDATE
                        password_hash = VALUES(password_hash),
                        rol = VALUES(rol);", conn, tx);

                cmd.Parameters.AddWithValue("@nombre", u.Nombre);
                cmd.Parameters.AddWithValue("@hash", u.PasswordHash);
                cmd.Parameters.AddWithValue("@rol", (int)u.Rol);
                cmd.Parameters.AddWithValue("@fecha", u.FechaRegistro);
                cmd.ExecuteNonQuery();
            }

            tx.Commit();
        }

        public bool CrearAdministradorInicial(Usuario usuario)
        {
            using var conn = new MySqlConnection(_connectionString);
            conn.Open();
            using var tx = conn.BeginTransaction(System.Data.IsolationLevel.Serializable);
            using var cmd = new MySqlCommand("SELECT nombre FROM usuarios WHERE rol = @rol LIMIT 1 FOR UPDATE", conn, tx);
            cmd.Parameters.AddWithValue("@rol", (int)Rol.Admin);
            if (cmd.ExecuteScalar() is not null)
                return false;

            Insertar(conn, tx, usuario);
            tx.Commit();
            return true;
        }

        public void AgregarPersonal(string administrador, Usuario usuario)
        {
            using var conn = new MySqlConnection(_connectionString);
            conn.Open();
            using var tx = conn.BeginTransaction();
            ExigirAdministrador(conn, tx, administrador);
            Insertar(conn, tx, usuario);
            tx.Commit();
        }

        public bool CambiarRolPersonal(string administrador, string nombre, Rol rol)
        {
            using var conn = new MySqlConnection(_connectionString);
            conn.Open();
            using var tx = conn.BeginTransaction();
            string cuentaActual = ExigirAdministrador(conn, tx, administrador);
            using var cmd = new MySqlCommand("""
                UPDATE usuarios
                SET rol = @rol
                WHERE LOWER(nombre) = LOWER(@nombre) AND nombre <> @administrador
                """, conn, tx);
            cmd.Parameters.AddWithValue("@rol", (int)rol);
            cmd.Parameters.AddWithValue("@nombre", nombre);
            cmd.Parameters.AddWithValue("@administrador", cuentaActual);
            bool cambiado = cmd.ExecuteNonQuery() > 0;
            tx.Commit();
            return cambiado;
        }

        private static string ExigirAdministrador(MySqlConnection conn, MySqlTransaction tx, string administrador)
        {
            using var cmd = new MySqlCommand("""
                SELECT nombre FROM usuarios WHERE LOWER(nombre) = LOWER(@nombre) AND rol = @admin FOR UPDATE
                """, conn, tx);
            cmd.Parameters.AddWithValue("@nombre", administrador);
            cmd.Parameters.AddWithValue("@admin", (int)Rol.Admin);
            return cmd.ExecuteScalar() as string ?? throw new UnauthorizedAccessException("Se requiere una cuenta de administrador.");
        }

        private static void Insertar(MySqlConnection conn, MySqlTransaction tx, Usuario usuario)
        {
            using var cmd = new MySqlCommand("""
                INSERT INTO usuarios (nombre, password_hash, rol, fecha_registro) VALUES (@nombre, @hash, @rol, @fecha)
                """, conn, tx);
            cmd.Parameters.AddWithValue("@nombre", usuario.Nombre);
            cmd.Parameters.AddWithValue("@hash", usuario.PasswordHash);
            cmd.Parameters.AddWithValue("@rol", (int)usuario.Rol);
            cmd.Parameters.AddWithValue("@fecha", usuario.FechaRegistro);

            try
            {
                cmd.ExecuteNonQuery();
            }
            catch (MySqlException ex) when (ex.ErrorCode == MySqlErrorCode.DuplicateKeyEntry)
            {
                throw new InvalidOperationException("Ya existe una cuenta con ese usuario.", ex);
            }
        }
    }
}
