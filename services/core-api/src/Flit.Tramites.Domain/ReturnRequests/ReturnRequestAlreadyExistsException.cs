namespace Flit.Tramites.Domain.ReturnRequests;

/// <summary>
/// AC2/AC3 — se intentó insertar una solicitud de devolución para un trámite que ya tiene una
/// (pendiente, aprobada o rechazada), violando el índice único
/// <c>uq_procedure_return_requests_per_instance</c> (HU #15120). No hay segundo intento: una vez
/// existe la fila, ningún otro intento de inserción debe prosperar. La capa de persistencia
/// (<c>ProcedureReturnRequestRepository.AddAsync</c>) traduce el <c>23505</c> de PostgreSQL a esta
/// excepción de dominio (checklist §B12: no reimplementar la unicidad en memoria).
/// </summary>
public sealed class ReturnRequestAlreadyExistsException : Exception
{
    public ReturnRequestAlreadyExistsException()
        : base("Ya existe una solicitud de devolución para este trámite.")
    {
    }
}
