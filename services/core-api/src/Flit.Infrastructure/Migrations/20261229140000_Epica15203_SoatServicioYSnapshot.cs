using Flit.Infrastructure.Persistence;
using Flit.Infrastructure.Persistence.Sql;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Flit.Infrastructure.Migrations;

/// <summary>
/// Épica #15203 · HU #15298 — tramos y primas SOAT, máximos del servicio FLIT, snapshot de la cotización y su
/// congelado. DDL: <c>231-Epica15203-soat-servicio-y-snapshot.sql</c>. ADR-0107 y ADR-0108 (Propuesto).
/// Sin Designer (atributos inline), como la 229 y la 230.
/// </summary>
[DbContext(typeof(FlitDbContext))]
[Migration("20261229140000_Epica15203_SoatServicioYSnapshot")]
public partial class Epica15203_SoatServicioYSnapshot : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder) =>
        migrationBuilder.Sql(EmbeddedDdl.LoadUp("231-Epica15203-soat-servicio-y-snapshot.sql"));

    /// <summary>
    /// PÉRDIDA DE DATOS: borra físicamente las primas SOAT ya retiradas (el UNIQUE del DDL 229 no distingue
    /// vigentes), los comparendos sin valor (el DDL 229 lo exige) y quita el motivo y el desglose de los rubros. Las cotizaciones se conservan: para restaurar la
    /// FK del año se crea la cabecera, sin tarifas, de los años cotizados que no la tengan.
    /// </summary>
    protected override void Down(MigrationBuilder migrationBuilder) =>
        migrationBuilder.Sql(
            """
            DROP TRIGGER IF EXISTS tr_procedure_instances_freeze_quote ON tramites.procedure_instances;
            DROP FUNCTION IF EXISTS tramites.trg_freeze_procedure_instance_quote();

            ALTER TABLE tramites.procedure_instance_quote_fines
                DROP CONSTRAINT IF EXISTS ck_procedure_instance_quote_fines_max,
                DROP CONSTRAINT IF EXISTS ck_procedure_instance_quote_fines_sin_documento;
            -- PÉRDIDA DE DATOS: ponerlos en 0 diría que no costaban nada.
            DELETE FROM tramites.procedure_instance_quote_fines WHERE amount_cop IS NULL;
            ALTER TABLE tramites.procedure_instance_quote_fines
                ALTER COLUMN amount_cop SET NOT NULL;

            DROP INDEX IF EXISTS tramites.uq_procedure_instance_quote_lines_concept;
            ALTER TABLE tramites.procedure_instance_quote_lines
                DROP CONSTRAINT IF EXISTS ck_procedure_instance_quote_lines_status_amount,
                DROP CONSTRAINT IF EXISTS ck_procedure_instance_quote_lines_max,
                DROP CONSTRAINT IF EXISTS ck_procedure_instance_quote_lines_detail,
                DROP COLUMN IF EXISTS reason_code,
                DROP COLUMN IF EXISTS detail;

            INSERT INTO admin.company_tariff_years (year)
            SELECT DISTINCT tariff_year FROM tramites.procedure_instance_quotes
            ON CONFLICT (year) DO NOTHING;
            ALTER TABLE tramites.procedure_instance_quotes
                DROP CONSTRAINT IF EXISTS ck_procedure_instance_quotes_year,
                DROP CONSTRAINT IF EXISTS ck_procedure_instance_quotes_max,
                DROP CONSTRAINT IF EXISTS fk_procedure_instance_quotes_years;
            ALTER TABLE tramites.procedure_instance_quotes
                ADD CONSTRAINT fk_procedure_instance_quotes_years
                    FOREIGN KEY (tariff_year) REFERENCES admin.company_tariff_years (year)
                    ON DELETE RESTRICT ON UPDATE RESTRICT;

            ALTER TABLE admin.company_flit_service_tariffs
                DROP CONSTRAINT IF EXISTS ck_company_flit_service_tariffs_amount;
            ALTER TABLE admin.company_flit_service_tariffs
                ADD CONSTRAINT ck_company_flit_service_tariffs_amount CHECK (amount_cop >= 0);

            -- PÉRDIDA DE DATOS: el UNIQUE de tres columnas no admite la prima retirada junto a la vigente.
            DELETE FROM admin.soat_renewal_tariffs WHERE deleted_at IS NOT NULL;
            DROP INDEX IF EXISTS admin.uq_soat_renewal_tariffs_current;
            ALTER TABLE admin.soat_renewal_tariffs
                DROP CONSTRAINT IF EXISTS uq_soat_renewal_tariffs,
                DROP CONSTRAINT IF EXISTS ck_soat_renewal_tariffs_amount,
                DROP COLUMN IF EXISTS deleted_at,
                DROP COLUMN IF EXISTS deleted_by;
            ALTER TABLE admin.soat_renewal_tariffs
                ADD CONSTRAINT uq_soat_renewal_tariffs
                    UNIQUE (tariff_year, vehicle_tariff_class_id, soat_displacement_band_id),
                ADD CONSTRAINT ck_soat_renewal_tariffs_amount CHECK (amount_cop >= 0);

            DROP TRIGGER IF EXISTS tr_soat_displacement_bands_audit ON catalogs.soat_displacement_bands;
            DROP TRIGGER IF EXISTS tr_soat_displacement_bands_row_version ON catalogs.soat_displacement_bands;
            ALTER TABLE catalogs.soat_displacement_bands
                DROP CONSTRAINT IF EXISTS ex_soat_displacement_bands_overlap,
                DROP CONSTRAINT IF EXISTS ck_soat_displacement_bands_max,
                DROP COLUMN IF EXISTS row_version;

            COMMENT ON COLUMN tramites.procedure_instance_quotes.tariff_year IS NULL;
            COMMENT ON COLUMN tramites.procedure_instance_quotes.frozen_at IS NULL;
            COMMENT ON COLUMN tramites.procedure_instance_quote_fines.amount_cop IS NULL;
            COMMENT ON COLUMN tramites.procedure_instance_quote_fines.document_type IS
                'Tipo de documento del actor (CC, CE, NIT, PAS, TI, PPT). NULL si source_kind = vehicle.';
            COMMENT ON COLUMN tramites.procedure_instance_quote_fines.document_number IS
                '@pii:high — número de documento del comprador o vendedor (Ley 1581). NULL si source_kind = vehicle.';
            """);
}
