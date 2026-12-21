namespace Flit.Admin.Domain.OtClientProcedures;

/// <summary>
/// HU #14966 (A5, Épica #14724, ADR-0099) — el trámite EXISTE en el organismo del usuario OT pero pertenece a un cliente
/// fuera de su alcance (lista <c>especificos</c> sin ese cliente, o <c>excepto_reservados</c> con ese cliente reservado).
/// La API responde 403 <see cref="Code"/> en vez del 404 «Trámite no encontrado». Un trámite inexistente, borrado,
/// no recibido o de otro organismo NO lanza esta excepción (sigue siendo 404). El mensaje no lleva datos del trámite
/// ni del cliente.
/// </summary>
public sealed class OtProcedureOutOfClientScopeException : Exception
{
    public const string Code = "OT_PROCEDURE_OUT_OF_SCOPE";

    public const string DefaultMessage = "No tienes alcance sobre este trámite: el cliente no está en tu asignación.";

    public OtProcedureOutOfClientScopeException()
        : base(DefaultMessage)
    {
    }

    public OtProcedureOutOfClientScopeException(string message)
        : base(message)
    {
    }

    public OtProcedureOutOfClientScopeException(string message, Exception innerException)
        : base(message, innerException)
    {
    }
}
