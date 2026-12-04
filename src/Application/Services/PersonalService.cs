using System.Text;
using BibliotecaV2.Core.Entities;
using BibliotecaV2.Core.Enums;
using BibliotecaV2.Core.Interfaces;

namespace BibliotecaV2.Application.Services;

public sealed class PersonalService(IPersonalRepository repositorio)
{
    public List<Usuario> ObtenerCuentas() => repositorio.ObtenerTodos();

    public void PrepararAdministradorInicial(string? nombre, string? contrasena)
    {
        if (string.IsNullOrWhiteSpace(nombre) && string.IsNullOrEmpty(contrasena))
            return;

        if (repositorio.ObtenerTodos().Any(usuario => usuario.Rol == Rol.Admin))
            return;

        repositorio.CrearAdministradorInicial(CrearCuenta(nombre ?? "", contrasena ?? "", Rol.Admin));
    }

    public void CrearPersonal(string administrador, string nombre, string contrasena, Rol rol)
    {
        repositorio.AgregarPersonal(administrador, CrearCuenta(nombre, contrasena, rol));
    }

    public bool CambiarRol(string administrador, string nombre, Rol rol)
    {
        ValidarRol(rol);
        if (string.Equals(administrador, nombre, StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("Usa otra cuenta de administrador para cambiar tu propio rol.");

        return repositorio.CambiarRolPersonal(administrador, nombre, rol);
    }

    private static Usuario CrearCuenta(string nombre, string contrasena, Rol rol)
    {
        ValidarRol(rol);
        nombre = nombre.Trim();
        if (nombre.Length is 0 or > 100 || nombre.Any(char.IsControl))
            throw new ArgumentException("Escribe un usuario de entre 1 y 100 caracteres.");

        if (contrasena.Length < 8 || Encoding.UTF8.GetByteCount(contrasena) > 72)
            throw new ArgumentException("La contraseña debe tener al menos 8 caracteres y como máximo 72 bytes UTF-8.");

        return new Usuario(nombre, BCrypt.Net.BCrypt.HashPassword(contrasena), rol);
    }

    private static void ValidarRol(Rol rol)
    {
        if (rol is not (Rol.Admin or Rol.Bibliotecario))
            throw new ArgumentException("Selecciona un rol de personal.");
    }
}
