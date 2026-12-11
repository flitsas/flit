using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Flit.Iruc.Api.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class LlenarPrecioPactadoHabilitaciones : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // Habilitaciones existentes sin precio pactado: el precio con el que se habilitaron queda como precio pactado del cliente.
            // Idempotente: solo toca cliente y servicio sin precio pactado. El historial va primero, porque la condición se lee antes.
            migrationBuilder.Sql("""
                INSERT INTO iruc.customer_price_history (id, tenant_id, service_id, plan_id, previous_amount, new_amount, changed_by, changed_at)
                SELECT gen_random_uuid(), f.tenant_id, f.service_id, NULL, NULL, f.unit_price, 'migracion-precio-pactado', now()
                FROM (
                    SELECT DISTINCT ON (h.tenant_id, h.service_id) h.tenant_id, h.service_id, h.unit_price
                    FROM iruc.enablements h
                    WHERE NOT EXISTS (
                        SELECT 1 FROM iruc.customer_prices p
                        WHERE p.tenant_id = h.tenant_id AND p.service_id = h.service_id AND p.plan_id IS NULL)
                    ORDER BY h.tenant_id, h.service_id, h.period_start) f;

                INSERT INTO iruc.customer_prices (id, tenant_id, service_id, plan_id, amount, currency, created_at, created_by)
                SELECT gen_random_uuid(), f.tenant_id, f.service_id, NULL, f.unit_price, 'COP', now(), 'migracion-precio-pactado'
                FROM (
                    SELECT DISTINCT ON (h.tenant_id, h.service_id) h.tenant_id, h.service_id, h.unit_price
                    FROM iruc.enablements h
                    WHERE NOT EXISTS (
                        SELECT 1 FROM iruc.customer_prices p
                        WHERE p.tenant_id = h.tenant_id AND p.service_id = h.service_id AND p.plan_id IS NULL)
                    ORDER BY h.tenant_id, h.service_id, h.period_start) f;
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // Retira solo lo que creó esta migración (marca «migracion-precio-pactado»).
            migrationBuilder.Sql("""
                DELETE FROM iruc.customer_prices WHERE created_by = 'migracion-precio-pactado';
                DELETE FROM iruc.customer_price_history WHERE changed_by = 'migracion-precio-pactado';
                """);
        }
    }
}
