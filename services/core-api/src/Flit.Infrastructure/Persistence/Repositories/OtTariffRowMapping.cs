using Flit.Admin.Domain.Plataforma.OtTariff;
using Flit.Infrastructure.Persistence.Entities.Admin;

namespace Flit.Infrastructure.Persistence.Repositories;

/// <summary>Paso entre la fila guardada y sus datos, igual para lo importado y lo escrito a mano.</summary>
internal static class OtTariffRowMapping
{
    public static TransitOfficeTariffRow NewEntity(
        OtTariffRowDraft draft, Guid transitOfficeId, short year, Guid? actorId, DateTimeOffset now)
    {
        var entity = new TransitOfficeTariffRow
        {
            Id = Guid.CreateVersion7(),
            TariffYear = year,
            TransitOfficeId = transitOfficeId,
            CreatedAt = now,
            CreatedBy = actorId,
        };
        Apply(entity, draft);
        return entity;
    }

    public static void Apply(TransitOfficeTariffRow entity, OtTariffRowDraft draft)
    {
        var parsed = draft.Parsed;
        entity.TemplateProcedureCode = parsed.TemplateProcedureCode;
        entity.ProcedureName = parsed.ProcedureName;
        entity.Variant = parsed.Variant;
        entity.VehicleTariffClassId = draft.VehicleTariffClassId;
        entity.DocumentName = parsed.DocumentName;
        entity.FlitTypeRaw = parsed.FlitTypeRaw;
        entity.ProcedureTypeId = draft.ProcedureTypeId;
        entity.OrganismRightsCop = parsed.OrganismRightsCop;
        entity.MinistryRightsCop = parsed.MinistryRightsCop;
        entity.RuntRightsCop = parsed.RuntRightsCop;
        entity.CuplCop = parsed.CuplCop;
        entity.LicenseOrPlateCop = parsed.LicenseOrPlateCop;
        entity.PlateSpeciesCop = parsed.PlateSpeciesCop;
        entity.PlateIssueCop = parsed.PlateIssueCop;
        entity.ProvisionalPermitCop = parsed.ProvisionalPermitCop;
        entity.TaxiStickersCop = parsed.TaxiStickersCop;
        entity.OperationCardCop = parsed.OperationCardCop;
        entity.TotalCop = parsed.TotalCop;
        entity.ConceptsSumCop = parsed.ConceptsSumCop;
        entity.ControlStatus = parsed.ControlStatus;
        entity.SourcePage = parsed.SourcePage;
        entity.Observation = parsed.Observation;
    }

    public static void Retire(TransitOfficeTariffRow entity, DateTimeOffset now, Guid? actorId, Guid? importId)
    {
        entity.IsCurrent = false;
        entity.RetiredAt = now;
        entity.RetiredBy = actorId;
        entity.RetiredByImportId = importId;
        entity.UpdatedAt = now;
        entity.UpdatedBy = actorId;
    }

    public static OtTariffRowDraft ToDraft(TransitOfficeTariffRow row) =>
        new()
        {
            VehicleTariffClassId = row.VehicleTariffClassId,
            ProcedureTypeId = row.ProcedureTypeId,
            Parsed = new OtTariffParsedRow
            {
                TemplateProcedureCode = row.TemplateProcedureCode,
                ProcedureName = row.ProcedureName,
                Variant = row.Variant,
                VehicleClassCode = string.Empty,
                DocumentName = row.DocumentName,
                FlitTypeRaw = row.FlitTypeRaw,
                OrganismRightsCop = row.OrganismRightsCop,
                MinistryRightsCop = row.MinistryRightsCop,
                RuntRightsCop = row.RuntRightsCop,
                CuplCop = row.CuplCop,
                LicenseOrPlateCop = row.LicenseOrPlateCop,
                PlateSpeciesCop = row.PlateSpeciesCop,
                PlateIssueCop = row.PlateIssueCop,
                ProvisionalPermitCop = row.ProvisionalPermitCop,
                TaxiStickersCop = row.TaxiStickersCop,
                OperationCardCop = row.OperationCardCop,
                TotalCop = row.TotalCop,
                SourcePage = row.SourcePage,
                Observation = row.Observation,
            },
        };
}
