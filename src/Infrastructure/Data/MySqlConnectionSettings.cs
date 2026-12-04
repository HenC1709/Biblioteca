using MySqlConnector;

namespace BibliotecaV2.Infrastructure.Data;

public static class MySqlConnectionSettings
{
    public static string ObtenerCadena()
    {
        var builder = new MySqlConnectionStringBuilder
        {
            Server = "localhost",
            Port = 3306,
            Database = "biblioteca_v2",
            UserID = "root",
            Password = Environment.GetEnvironmentVariable("BIBLIOTECA_DB_PASS") ?? ""
        };

        string? raw = Environment.GetEnvironmentVariable("BIBLIOTECA_DB_CONN");
        if (string.IsNullOrWhiteSpace(raw))
            return builder.ConnectionString;

        foreach (string part in raw.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            int eqIdx = part.IndexOf('=');
            if (eqIdx <= 0)
            {
                // Admite cadenas locales antiguas que omitían la clave de la contraseña.
                builder.Password = part;
                continue;
            }

            string key = part[..eqIdx].Trim();
            string val = part[(eqIdx + 1)..].Trim();

            if (key.Equals("Server", StringComparison.OrdinalIgnoreCase) || key.Equals("Host", StringComparison.OrdinalIgnoreCase))
                builder.Server = val;
            else if (key.Equals("Port", StringComparison.OrdinalIgnoreCase) && uint.TryParse(val, out uint port))
                builder.Port = port;
            else if (key.Equals("Database", StringComparison.OrdinalIgnoreCase))
                builder.Database = val;
            else if (key.Equals("User", StringComparison.OrdinalIgnoreCase) || key.Equals("Uid", StringComparison.OrdinalIgnoreCase) || key.Equals("User Id", StringComparison.OrdinalIgnoreCase))
                builder.UserID = val;
            else if (key.Equals("Password", StringComparison.OrdinalIgnoreCase) || key.Equals("Pwd", StringComparison.OrdinalIgnoreCase))
                builder.Password = val;
        }

        return builder.ConnectionString;
    }
}
