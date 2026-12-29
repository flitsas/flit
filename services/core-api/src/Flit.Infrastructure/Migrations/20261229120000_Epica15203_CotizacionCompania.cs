using Flit.Infrastructure.Persistence;
using Flit.Infrastructure.Persistence.Sql;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Flit.Infrastructure.Migrations;

/// <summary>
/// Épica #15203 · Features #15280–#15287 — schema de cotización de trámite de compañía.
/// DDL: <c>226-Epica15203-cotizacion-compania.sql</c>. ADR-0104 y ADR-0105 (Propuesto).
/// Sin Designer (atributos inline). No toca <c>admin.persona_natural_tariffs</c> ni
/// <c>tramites.procedure_instance_commercial.valor_venta</c>.
/// </summary>
[DbContext(typeof(FlitDbContext))]
[Migration("20261229120000_Epica15203_CotizacionCompania")]
public partial class Epica15203_CotizacionCompania : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder) =>
        migrationBuilder.Sql(EmbeddedDdl.LoadUp("226-Epica15203-cotizacion-compania.sql"));

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder) =>
        migrationBuilder.Sql(
            """
            DROP TRIGGER IF EXISTS tr_procedure_instance_quote_reconciliations_audit ON tramites.procedure_instance_quote_reconciliations;
            DROP TRIGGER IF EXISTS tr_procedure_instance_quote_reconciliations_row_version ON tramites.procedure_instance_quote_reconciliations;
            DROP TRIGGER IF EXISTS tr_procedure_instance_quote_fines_row_version ON tramites.procedure_instance_quote_fines;
            DROP TRIGGER IF EXISTS tr_procedure_instance_quote_lines_audit ON tramites.procedure_instance_quote_lines;
            DROP TRIGGER IF EXISTS tr_procedure_instance_quote_lines_row_version ON tramites.procedure_instance_quote_lines;
            DROP TRIGGER IF EXISTS tr_procedure_instance_quotes_audit ON tramites.procedure_instance_quotes;
            DROP TRIGGER IF EXISTS tr_procedure_instance_quotes_row_version ON tramites.procedure_instance_quotes;
            DROP TRIGGER IF EXISTS tr_company_flit_service_tariffs_audit ON admin.company_flit_service_tariffs;
            DROP TRIGGER IF EXISTS tr_company_flit_service_tariffs_row_version ON admin.company_flit_service_tariffs;
            DROP TRIGGER IF EXISTS tr_soat_renewal_tariffs_audit ON admin.soat_renewal_tariffs;
            DROP TRIGGER IF EXISTS tr_soat_renewal_tariffs_row_version ON admin.soat_renewal_tariffs;
            DROP TRIGGER IF EXISTS tr_transit_office_tariff_rows_audit ON admin.transit_office_tariff_rows;
            DROP TRIGGER IF EXISTS tr_transit_office_tariff_rows_row_version ON admin.transit_office_tariff_rows;
            DROP TRIGGER IF EXISTS tr_transit_office_tariff_imports_audit ON admin.transit_office_tariff_imports;
            DROP TRIGGER IF EXISTS tr_transit_office_tariff_imports_row_version ON admin.transit_office_tariff_imports;
            DROP TRIGGER IF EXISTS tr_transit_office_year_settings_audit ON admin.transit_office_year_settings;
            DROP TRIGGER IF EXISTS tr_transit_office_year_settings_row_version ON admin.transit_office_year_settings;
            DROP TRIGGER IF EXISTS tr_company_tariff_years_audit ON admin.company_tariff_years;
            DROP TRIGGER IF EXISTS tr_company_tariff_years_row_version ON admin.company_tariff_years;

            DROP POLICY IF EXISTS tenant_isolation ON tramites.procedure_instance_quote_reconciliations;
            DROP POLICY IF EXISTS tenant_isolation ON tramites.procedure_instance_quote_fines;
            DROP POLICY IF EXISTS tenant_isolation ON tramites.procedure_instance_quote_lines;
            DROP POLICY IF EXISTS tenant_isolation ON tramites.procedure_instance_quotes;
            DROP POLICY IF EXISTS tenant_isolation ON admin.company_flit_service_tariffs;

            DROP TABLE IF EXISTS tramites.procedure_instance_quote_reconciliations;
            DROP TABLE IF EXISTS tramites.procedure_instance_quote_fines;
            DROP TABLE IF EXISTS tramites.procedure_instance_quote_lines;
            DROP TABLE IF EXISTS tramites.procedure_instance_quotes;
            DROP TABLE IF EXISTS admin.company_flit_service_tariffs;
            DROP TABLE IF EXISTS admin.soat_renewal_tariffs;
            DROP TABLE IF EXISTS admin.transit_office_tariff_rows;
            DROP TABLE IF EXISTS admin.transit_office_tariff_imports;
            DROP TABLE IF EXISTS admin.transit_office_year_settings;
            DROP TABLE IF EXISTS admin.company_tariff_years;
            DROP TABLE IF EXISTS catalogs.transit_office_vehicle_class_maps;
            DROP TABLE IF EXISTS catalogs.runt_vehicle_class_maps;
            DROP TABLE IF EXISTS catalogs.soat_displacement_bands;
            DROP TABLE IF EXISTS catalogs.ot_tariff_procedure_codes;
            DROP TABLE IF EXISTS catalogs.vehicle_tariff_classes;
            """);
}
