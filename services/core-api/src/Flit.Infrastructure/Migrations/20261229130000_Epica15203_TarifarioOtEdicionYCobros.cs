using Flit.Infrastructure.Persistence;
using Flit.Infrastructure.Persistence.Sql;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Flit.Infrastructure.Migrations;

/// <summary>
/// Épica #15203 · HU #15316 — origen y retiro de filas del tarifario, avisos del lote y cobros adicionales.
/// DDL: <c>230-Epica15203-tarifario-ot-edicion-y-cobros.sql</c>. ADR-0107 (Propuesto).
/// Sin Designer (atributos inline), como la 229.
/// </summary>
[DbContext(typeof(FlitDbContext))]
[Migration("20261229130000_Epica15203_TarifarioOtEdicionYCobros")]
public partial class Epica15203_TarifarioOtEdicionYCobros : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder) =>
        migrationBuilder.Sql(EmbeddedDdl.LoadUp("230-Epica15203-tarifario-ot-edicion-y-cobros.sql"));

    /// <summary>
    /// PÉRDIDA DE DATOS: las filas con control <c>REVISAR</c> pasan a <c>OK</c>, porque el CHECK del DDL 229 no
    /// admite ese valor, y volver a subir no las recupera. También se pierden los cobros adicionales, el origen
    /// y el retiro de las filas, y los avisos y conteos propios de cada lote.
    /// </summary>
    protected override void Down(MigrationBuilder migrationBuilder) =>
        migrationBuilder.Sql(
            """
            DROP TRIGGER IF EXISTS tr_transit_office_additional_charges_audit ON admin.transit_office_additional_charges;
            DROP TRIGGER IF EXISTS tr_transit_office_additional_charges_row_version ON admin.transit_office_additional_charges;
            DROP TABLE IF EXISTS admin.transit_office_additional_charges;

            ALTER TABLE admin.transit_office_tariff_imports
                DROP CONSTRAINT IF EXISTS ck_transit_office_tariff_imports_source_format,
                DROP CONSTRAINT IF EXISTS ck_transit_office_tariff_imports_file_tax_flag,
                DROP CONSTRAINT IF EXISTS ck_transit_office_tariff_imports_counts;
            ALTER TABLE admin.transit_office_tariff_imports
                DROP COLUMN IF EXISTS source_format,
                DROP COLUMN IF EXISTS sin_tipo_activo_count,
                DROP COLUMN IF EXISTS variante_count,
                DROP COLUMN IF EXISTS control_no_ok_count,
                DROP COLUMN IF EXISTS tipo_no_reconocido_count,
                DROP COLUMN IF EXISTS manual_updated_count,
                DROP COLUMN IF EXISTS manual_retired_count,
                DROP COLUMN IF EXISTS additional_charge_count,
                DROP COLUMN IF EXISTS file_tax_flag,
                DROP COLUMN IF EXISTS base_fingerprint,
                DROP COLUMN IF EXISTS preview_notices;
            ALTER TABLE admin.transit_office_tariff_imports
                ADD CONSTRAINT ck_transit_office_tariff_imports_counts
                    CHECK (row_count >= 0 AND inserted_count >= 0 AND updated_count >= 0 AND retired_count >= 0);

            DROP INDEX IF EXISTS admin.uq_transit_office_tariff_rows_type_class_current;
            DROP INDEX IF EXISTS admin.ix_transit_office_tariff_rows_retired_by_import;

            -- PÉRDIDA DE DATOS: el CHECK de cuatro valores no admite REVISAR; no se puede reconstruir después.
            UPDATE admin.transit_office_tariff_rows SET control_status = 'OK' WHERE control_status = 'REVISAR';

            ALTER TABLE admin.transit_office_tariff_rows
                DROP CONSTRAINT IF EXISTS ck_transit_office_tariff_rows_origin,
                DROP CONSTRAINT IF EXISTS ck_transit_office_tariff_rows_retired,
                DROP CONSTRAINT IF EXISTS fk_transit_office_tariff_rows_retired_by_import,
                DROP CONSTRAINT IF EXISTS ck_transit_office_tariff_rows_control_status,
                DROP CONSTRAINT IF EXISTS ck_transit_office_tariff_rows_total,
                DROP CONSTRAINT IF EXISTS ck_transit_office_tariff_rows_organism_rights,
                DROP CONSTRAINT IF EXISTS ck_transit_office_tariff_rows_ministry_rights,
                DROP CONSTRAINT IF EXISTS ck_transit_office_tariff_rows_runt_rights,
                DROP CONSTRAINT IF EXISTS ck_transit_office_tariff_rows_cupl,
                DROP CONSTRAINT IF EXISTS ck_transit_office_tariff_rows_license_or_plate,
                DROP CONSTRAINT IF EXISTS ck_transit_office_tariff_rows_plate_species,
                DROP CONSTRAINT IF EXISTS ck_transit_office_tariff_rows_plate_issue,
                DROP CONSTRAINT IF EXISTS ck_transit_office_tariff_rows_provisional_permit,
                DROP CONSTRAINT IF EXISTS ck_transit_office_tariff_rows_taxi_stickers,
                DROP CONSTRAINT IF EXISTS ck_transit_office_tariff_rows_operation_card,
                DROP COLUMN IF EXISTS origin,
                DROP COLUMN IF EXISTS retired_at,
                DROP COLUMN IF EXISTS retired_by,
                DROP COLUMN IF EXISTS retired_by_import_id;
            ALTER TABLE admin.transit_office_tariff_rows
                ADD CONSTRAINT ck_transit_office_tariff_rows_control_status
                    CHECK (control_status IN ('OK', 'SIN DESGLOSE', 'TOTAL EN CERO', 'FALTA TOTAL')),
                ADD CONSTRAINT ck_transit_office_tariff_rows_total
                    CHECK (total_cop IS NULL OR total_cop >= 0),
                ADD CONSTRAINT ck_transit_office_tariff_rows_organism_rights
                    CHECK (organism_rights_cop IS NULL OR organism_rights_cop >= 0),
                ADD CONSTRAINT ck_transit_office_tariff_rows_ministry_rights
                    CHECK (ministry_rights_cop IS NULL OR ministry_rights_cop >= 0),
                ADD CONSTRAINT ck_transit_office_tariff_rows_runt_rights
                    CHECK (runt_rights_cop IS NULL OR runt_rights_cop >= 0),
                ADD CONSTRAINT ck_transit_office_tariff_rows_cupl
                    CHECK (cupl_cop IS NULL OR cupl_cop >= 0),
                ADD CONSTRAINT ck_transit_office_tariff_rows_license_or_plate
                    CHECK (license_or_plate_cop IS NULL OR license_or_plate_cop >= 0),
                ADD CONSTRAINT ck_transit_office_tariff_rows_plate_species
                    CHECK (plate_species_cop IS NULL OR plate_species_cop >= 0),
                ADD CONSTRAINT ck_transit_office_tariff_rows_plate_issue
                    CHECK (plate_issue_cop IS NULL OR plate_issue_cop >= 0),
                ADD CONSTRAINT ck_transit_office_tariff_rows_provisional_permit
                    CHECK (provisional_permit_cop IS NULL OR provisional_permit_cop >= 0),
                ADD CONSTRAINT ck_transit_office_tariff_rows_taxi_stickers
                    CHECK (taxi_stickers_cop IS NULL OR taxi_stickers_cop >= 0),
                ADD CONSTRAINT ck_transit_office_tariff_rows_operation_card
                    CHECK (operation_card_cop IS NULL OR operation_card_cop >= 0);
            """);
}
