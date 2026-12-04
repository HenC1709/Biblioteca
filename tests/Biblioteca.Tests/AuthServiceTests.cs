using BibliotecaV2.Application.Services;
using BibliotecaV2.Core.Entities;
using BibliotecaV2.Core.Enums;
using BibliotecaV2.Core.Exceptions;
using BibliotecaV2.Core.Interfaces;

namespace BibliotecaV2.Tests;

public sealed class AuthServiceTests
{
    private const string ClavePrueba = "clave-solo-de-prueba";
    private static readonly string HashPrueba = BCrypt.Net.BCrypt.HashPassword(ClavePrueba, workFactor: 4);

    [Theory]
    [InlineData(Rol.Bibliotecario)]
    [InlineData(Rol.Admin)]
    public void IniciaYCierraSesionDePersonalConClaveValida(Rol rol)
    {
        var usuario = new Usuario("operador", HashPrueba, rol);
        var sesion = new SessionService();
        var auth = new AuthService(new UsuariosEnMemoria(usuario), sesion);

        Assert.Same(usuario, auth.Login(usuario.Nombre, ClavePrueba));
        Assert.Same(usuario, sesion.UsuarioActual);
        Assert.True(sesion.EstaAutenticado);

        auth.Logout();
        Assert.False(sesion.EstaAutenticado);
        Assert.Null(sesion.UsuarioActual);
    }

    [Theory]
    [InlineData(Rol.SinAcceso)]
    [InlineData((Rol)99)]
    public void UnaCuentaSinRolDePersonalNoPuedeEntrar(Rol rol)
    {
        var usuario = new Usuario("cuenta-historica", HashPrueba, rol);
        var sesion = new SessionService();
        var auth = new AuthService(new UsuariosEnMemoria(usuario), sesion);

        Assert.Throws<CredencialesInvalidasException>(() => auth.Login(usuario.Nombre, ClavePrueba));
        Assert.False(sesion.EstaAutenticado);
    }

    [Theory]
    [InlineData("operador", "clave-incorrecta")]
    [InlineData("desconocido", ClavePrueba)]
    public void RechazaCredencialesInvalidasSinAbrirSesion(string nombre, string clave)
    {
        var sesion = new SessionService();
        var operador = new Usuario("operador", HashPrueba, Rol.Admin);
        var auth = new AuthService(new UsuariosEnMemoria(operador), sesion);

        Assert.Throws<CredencialesInvalidasException>(() => auth.Login(nombre, clave));
        Assert.False(sesion.EstaAutenticado);
    }

    [Theory]
    [InlineData(0, Rol.SinAcceso)]
    [InlineData(1, Rol.Bibliotecario)]
    [InlineData(2, Rol.Admin)]
    public void ConservaElCodigoDelRolPersistido(int codigo, Rol rol)
    {
        Assert.Equal(codigo, (int)rol);
    }

    private sealed class UsuariosEnMemoria(params Usuario[] usuarios) : IUsuarioRepository
    {
        public List<Usuario> ObtenerTodos() => usuarios.ToList();

        public Usuario? ObtenerPorNombre(string nombre) =>
            usuarios.SingleOrDefault(usuario => usuario.Nombre.Equals(nombre, StringComparison.OrdinalIgnoreCase));

        public void Guardar(List<Usuario> lista) => throw new NotSupportedException();
    }
}
