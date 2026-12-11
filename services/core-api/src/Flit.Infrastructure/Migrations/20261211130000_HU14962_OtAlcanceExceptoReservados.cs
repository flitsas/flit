using Flit.Infrastructure.Persistence;
using Flit.Infrastructure.Persistence.Sql;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Flit.Infrastructure.Migrations;

/// <summary>
/// HU #14962 (A1) — Épica #14724: modo de alcance <c>excepto_reservados</c> (CHECK ampliado, <c>mode</c> a varchar(24)), índice
/// parcial, cabecera <c>admin.ot_invitation_client_scopes</c> y backfill idempotente a 'todos' explícito. DDL:
/// <c>216-HU14962-ot-alcance-modo-excepto-reservados.sql</c>. Lleva los atributos inline (sin Designer): sin ellos la migración
/// no se descubre y no corre al arrancar.
/// <para>Down: se niega si existen filas con el modo nuevo (usuarios o cabeceras de invitación), porque revertir el CHECK las
/// invalidaría y el código previo las leería como «sin restricción»: primero hay que devolver esos usuarios a 'todos'.
/// El backfill no se revierte (una fila 'todos' equivale a la ausencia).</para>
/// </summary>
[DbContext(typeof(FlitDbContext))]
[Migration("20261211130000_HU14962_OtAlcanceExceptoReservados")]
public partial class HU14962_OtAlcanceExceptoReservados : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder) =>
        migrationBuilder.Sql(EmbeddedDdl.LoadUp("216-HU14962-ot-alcance-modo-excepto-reservados.sql"));

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder) =>
        migrationBuilder.Sql("""
            DO $$
            BEGIN
                IF EXISTS (SELECT 1 FROM admin.ot_user_client_scopes WHERE mode = 'excepto_reservados')
                   OR EXISTS (SELECT 1 FROM admin.ot_invitation_client_scopes) THEN
                    RAISE EXCEPTION 'No se puede revertir 216: hay alcances con modo excepto_reservados. Devuelva esos usuarios a todos y elimine las cabeceras de invitación antes.';
                END IF;
            END $$;
            DROP TABLE IF EXISTS admin.ot_invitation_client_scopes;
            DROP INDEX IF EXISTS admin.ix_ot_user_client_scopes_office_especificos;
            ALTER TABLE admin.ot_user_client_scopes DROP CONSTRAINT IF EXISTS ck_ot_user_client_scopes_mode;
            ALTER TABLE admin.ot_user_client_scopes ADD CONSTRAINT ck_ot_user_client_scopes_mode CHECK (mode IN ('todos', 'especificos'));
            ALTER TABLE admin.ot_user_client_scopes ALTER COLUMN mode TYPE varchar(12);
            COMMENT ON COLUMN admin.ot_user_client_scopes.mode IS
                'todos = todas las compañías cliente del OT; especificos = solo las de ot_user_client_scope_clients (mínimo 1).';
            """);
}
