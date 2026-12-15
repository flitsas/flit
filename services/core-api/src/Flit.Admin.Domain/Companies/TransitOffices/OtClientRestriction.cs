using System.Diagnostics.CodeAnalysis;
using System.Linq.Expressions;

namespace Flit.Admin.Domain.Companies.TransitOffices;

/// <summary>Forma del recorte de compañías cliente de un usuario OT.</summary>
public enum OtClientRestrictionKind
{
    /// <summary>Solo las compañías de <see cref="OtClientRestriction.Ids"/> (lista vacía = no ve nada, falla cerrado).</summary>
    Specific,

    /// <summary>Todo menos las compañías de <see cref="OtClientRestriction.Ids"/> (reservadas por OTROS usuarios).</summary>
    ExceptReserved,
}

/// <summary>
/// Recorte de compañías cliente de un usuario del OT (ADR-0099). <c>null</c> en el resolver significa «sin restricción»;
/// un valor de este tipo SIEMPRE restringe. Lista PERMITIDA (<see cref="OtClientRestrictionKind.Specific"/>) o lista
/// EXCLUIDA (<see cref="OtClientRestrictionKind.ExceptReserved"/>): cada consumidor la aplica a su propio universo con
/// <see cref="Apply(IReadOnlyList{Guid})"/> / <see cref="Apply{T}"/> / <see cref="Allows"/>, sin acoplar el resolver al convenio.
/// </summary>
public sealed record OtClientRestriction(OtClientRestrictionKind Kind, IReadOnlyList<Guid> Ids)
{
    /// <summary>Restricción por lista permitida.</summary>
    public static OtClientRestriction Specific(IEnumerable<Guid> allowed) =>
        new(OtClientRestrictionKind.Specific, [.. allowed.Distinct()]);

    /// <summary>Restricción «todo excepto» las reservadas por otros.</summary>
    public static OtClientRestriction ExceptReserved(IEnumerable<Guid> reserved) =>
        new(OtClientRestrictionKind.ExceptReserved, [.. reserved.Distinct()]);

    /// <summary>¿Puede el usuario ver a esta compañía cliente?</summary>
    public bool Allows(Guid clientTenantId) => Kind switch
    {
        OtClientRestrictionKind.Specific => Ids.Contains(clientTenantId),
        OtClientRestrictionKind.ExceptReserved => !Ids.Contains(clientTenantId),
        _ => false, // fail-closed ante un tipo desconocido
    };

    /// <summary>Recorta un universo de compañías (intersecta o resta según el tipo).</summary>
    public IReadOnlyList<Guid> Apply(IReadOnlyList<Guid> universe)
    {
        ArgumentNullException.ThrowIfNull(universe);
        return Kind switch
        {
            OtClientRestrictionKind.Specific => [.. universe.Intersect(Ids)],
            OtClientRestrictionKind.ExceptReserved => [.. universe.Except(Ids)],
            _ => [],
        };
    }

    /// <summary>Recorta una consulta por la compañía que devuelve <paramref name="tenant"/> (traducible por EF).</summary>
    [UnconditionalSuppressMessage("Trimming", "IL2026", Justification = "Árbol de expresión sobre tipos propios (IdsHolder, Enumerable.Contains<Guid>) consumido por EF Core; no se recorta.")]
    [UnconditionalSuppressMessage("AOT", "IL3050", Justification = "Genérico instanciado con Guid (valor conocido).")]
    public IQueryable<T> Apply<T>(IQueryable<T> query, Expression<Func<T, Guid>> tenant)
    {
        ArgumentNullException.ThrowIfNull(query);
        ArgumentNullException.ThrowIfNull(tenant);

        if (Kind is not (OtClientRestrictionKind.Specific or OtClientRestrictionKind.ExceptReserved))
        {
            return query.Where(_ => false);
        }

        // Variable capturada (no constante) para que EF la parametrice en vez de inlinear la lista.
        var holder = new IdsHolder(Ids.ToArray());
        var idsExpr = Expression.Property(Expression.Constant(holder), nameof(IdsHolder.Ids));
        Expression contains = Expression.Call(
            typeof(Enumerable), nameof(Enumerable.Contains), [typeof(Guid)], idsExpr, tenant.Body);
        if (Kind == OtClientRestrictionKind.ExceptReserved)
        {
            contains = Expression.Not(contains);
        }

        return query.Where(Expression.Lambda<Func<T, bool>>(contains, tenant.Parameters));
    }

    private sealed class IdsHolder(Guid[] ids)
    {
        public Guid[] Ids { get; } = ids;
    }
}
