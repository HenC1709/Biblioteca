using BibliotecaV2.Application.Services;
using BibliotecaV2.Core.Entities;
using BibliotecaV2.Core.Enums;
using BibliotecaV2.Core.Interfaces;

namespace BibliotecaV2.Tests;

public sealed class PersonalServiceTests
{
    [Fact]
    public void CreaUnAdministradorInicialConHashYNoLoReemplaza()
    {
        var repositorio = new RepositorioPersonalEnMemoria();
        var personal = new PersonalService(repositorio);

        personal.PrepararAdministradorInicial(null, null);
        Assert.Empty(personal.ObtenerCuentas());

        personal.PrepararAdministradorInicial(" inicial ", "clave-ficticia-1");
        personal.PrepararAdministradorInicial("otro", "clave-ficticia-2");

        Usuario administrador = Assert.Single(personal.ObtenerCuentas());
        Assert.Equal("inicial", administrador.Nombre);
        Assert.Equal(Rol.Admin, administrador.Rol);
        Assert.True(BCrypt.Net.BCrypt.Verify("clave-ficticia-1", administrador.PasswordHash));
    }

    [Fact]
    public void NoPermiteCrearUnaCuentaSinAccesoNiCambiarElRolPropio()
    {
        var personal = new PersonalService(new RepositorioPersonalEnMemoria());

        Assert.Throws<ArgumentException>(() => personal.CrearPersonal("admin", "personal", "clave-ficticia", Rol.SinAcceso));
        Assert.Throws<InvalidOperationException>(() => personal.CambiarRol("admin", "ADMIN", Rol.Bibliotecario));
    }

    private sealed class RepositorioPersonalEnMemoria : IPersonalRepository
    {
        private readonly List<Usuario> _usuarios = [];

        public List<Usuario> ObtenerTodos() => _usuarios.ToList();

        public bool CrearAdministradorInicial(Usuario usuario)
        {
            _usuarios.Add(usuario);
            return true;
        }

        public Usuario? ObtenerPorNombre(string nombre) => throw new NotSupportedException();
        public void Guardar(List<Usuario> usuarios) => throw new NotSupportedException();
        public void AgregarPersonal(string administrador, Usuario usuario) => throw new NotSupportedException();
        public bool CambiarRolPersonal(string administrador, string nombre, Rol rol) => throw new NotSupportedException();
    }
}
