using BibliotecaV2.Core.Entities;
using BibliotecaV2.Core.Enums;

namespace BibliotecaV2.Core.Interfaces;

public interface IPersonalRepository : IUsuarioRepository
{
    bool CrearAdministradorInicial(Usuario usuario);
    void AgregarPersonal(string administrador, Usuario usuario);
    bool CambiarRolPersonal(string administrador, string nombre, Rol rol);
}
