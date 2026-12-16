using Flit.Tramites.Domain.Entities;
using Flit.Infrastructure.Persistence.Schemas;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Flit.Infrastructure.Persistence.Configurations.Tramites;

internal sealed class ProcedureInstanceBiometricValidationConfiguration
    : IEntityTypeConfiguration<ProcedureInstanceBiometricValidation>
{
    public void Configure(EntityTypeBuilder<ProcedureInstanceBiometricValidation> builder)
    {
        builder.ToTable("procedure_instance_biometric_validations", SchemaNames.Tramites, t =>
            t.HasTrigger("tr_procedure_instance_biometric_validations_audit"));

        builder.HasKey(x => x.Id);
        builder.Property(x => x.Id).HasDefaultValueSql("uuidv7()");

        builder.Property(x => x.PartyRole).HasColumnName("party_role").HasMaxLength(20);
        // HU #13246 — ficha del mandatario dueña de la validación (party_role = 'mandatario'). FK a admin.mandate_signers
        // (RESTRICT) y CHECKs de coherencia viven en el DDL 129; aquí solo el mapeo de la columna y su índice.
        builder.Property(x => x.MandateSignerId).HasColumnName("mandate_signer_id");
        builder.HasIndex(x => new { x.MandateSignerId, x.CreatedAt })
            .HasDatabaseName("ix_biometric_validations_mandate_signer")
            .HasFilter("mandate_signer_id IS NOT NULL");
        // HU #14044 — ancla de las validaciones del portal de Persona Natural (DDL 160): la solicitud y el rol del actor.
        // Los CHECKs (van juntas) y los índices únicos en vuelo viven en el DDL; aquí el mapeo y el índice de lectura.
        builder.Property(x => x.PortalSolicitudRef).HasColumnName("portal_solicitud_ref").HasMaxLength(100);
        builder.Property(x => x.PortalParte).HasColumnName("portal_parte").HasMaxLength(40);
        builder.HasIndex(x => new { x.PortalSolicitudRef, x.PortalParte, x.CreatedAt })
            .HasDatabaseName("ix_biometric_validations_portal_solicitud")
            .HasFilter("portal_solicitud_ref IS NOT NULL");
        builder.Property(x => x.Name).HasColumnName("name").HasMaxLength(320).IsRequired(); // Bug #13304: = actors.full_name (DDL 132)
        builder.Property(x => x.DocumentType).HasColumnName("document_type").HasMaxLength(20).IsRequired();
        builder.Property(x => x.DocumentNumber).HasColumnName("document_number").HasMaxLength(40).IsRequired();
        builder.Property(x => x.Email).HasColumnName("email").HasMaxLength(320).IsRequired();
        // Bug #12376, defecto 3 — correo con el que se creó el registro, inmutable (ver XML doc de la
        // entidad). Default '' para filas insertadas sin el campo explícito (fixtures/tests antiguos).
        builder.Property(x => x.RegisteredEmail).HasColumnName("registered_email").HasMaxLength(320)
            .IsRequired().HasDefaultValue("");
        builder.Property(x => x.Status).HasColumnName("status").HasMaxLength(40).IsRequired().HasDefaultValue("enviado");
        builder.Property(x => x.TokenHash).HasColumnName("token_hash").HasMaxLength(64).IsRequired();
        // HU #14305 — token de la captura manual cifrado (Data Protection); nulo salvo mientras espera la captura (DDL 170).
        builder.Property(x => x.ManualCaptureTokenEncrypted).HasColumnName("manual_capture_token_encrypted").HasMaxLength(2000);
        builder.Property(x => x.ExpiresAt).HasColumnName("expires_at").IsRequired();
        builder.Property(x => x.Attempts).HasColumnName("attempts").IsRequired().HasDefaultValue(0);
        builder.Property(x => x.MaxAttempts).HasColumnName("max_attempts").IsRequired().HasDefaultValue(5);
        // Clave del último intento contado (dedup del conteo de reintentos Kyverum). Texto tomado del CUERPO del
        // webhook (closedAt/ts/requestId); se compara exacto, sin parsear.
        builder.Property(x => x.LastAttemptAt).HasColumnName("last_attempt_at").HasMaxLength(40);
        // Sondeos del worker de reconciliación en la ventana de espera actual (presupuesto: se calla al llegar a 3).
        builder.Property(x => x.ReconcilePollCount).HasColumnName("reconcile_poll_count").IsRequired().HasDefaultValue(0);
        builder.Property(x => x.Score).HasColumnName("score");
        builder.Property(x => x.Detail).HasColumnName("detail").HasColumnType("jsonb");
        builder.Property(x => x.FacePhotoPath).HasColumnName("face_photo_path").HasMaxLength(1000);
        builder.Property(x => x.SignatureImagePath).HasColumnName("signature_image_path").HasMaxLength(1000);
        builder.Property(x => x.SignatureImageSha256).HasColumnName("signature_image_sha256").HasMaxLength(64);
        builder.Property(x => x.IdFrontPhotoPath).HasColumnName("id_front_photo_path").HasMaxLength(1000);
        builder.Property(x => x.IdBackPhotoPath).HasColumnName("id_back_photo_path").HasMaxLength(1000);
        builder.Property(x => x.ValidatedAt).HasColumnName("validated_at");
        builder.Property(x => x.CreatedAt).HasColumnName("created_at").IsRequired();
        builder.Property(x => x.UpdatedAt).HasColumnName("updated_at");

        // HU #10943 (CF-03) — tope + cooldown de reenvíos de la prevalidación standalone.
        builder.Property(x => x.ResendCount).HasColumnName("resend_count").IsRequired().HasDefaultValue(0);
        builder.Property(x => x.LastResentAt).HasColumnName("last_resent_at");
        // Épica #14777 — cupo de rondas congelado al crear la validación (DDL 222).
        builder.Property(x => x.RondasMaximasAplicables).HasColumnName("rondas_maximas_aplicables")
            .IsRequired().HasDefaultValue(3);
        builder.Property(x => x.LimiteRondasActivo).HasColumnName("limite_rondas_activo")
            .IsRequired().HasDefaultValue(true);

        // HU #13283 — identidad manual (DDL 130). Todas NULL; CHECKs de status/provider/approval_origin viven en el DDL.
        builder.Property(x => x.ApprovalOrigin).HasColumnName("approval_origin");
        builder.Property(x => x.ManualActivatedBy).HasColumnName("manual_activated_by");
        builder.Property(x => x.ManualActivatedAt).HasColumnName("manual_activated_at");
        builder.Property(x => x.ConsentAt).HasColumnName("consent_at");
        builder.Property(x => x.ConsentIp).HasColumnName("consent_ip");
        builder.Property(x => x.ConsentTextVersion).HasColumnName("consent_text_version");
        builder.Property(x => x.ReviewedBy).HasColumnName("reviewed_by");
        builder.Property(x => x.ReviewedAt).HasColumnName("reviewed_at");
        builder.Property(x => x.RejectionReasonCode).HasColumnName("rejection_reason_code");
        // HU #14310 (DDL 171) — resultado de la validación de cada foto en el dispositivo; NULL en capturas anteriores.
        builder.Property(x => x.FaceCheckStatus).HasColumnName("face_check_status").HasMaxLength(20);
        builder.Property(x => x.FaceCheckReason).HasColumnName("face_check_reason").HasMaxLength(30);
        builder.Property(x => x.IdFrontCheckStatus).HasColumnName("id_front_check_status").HasMaxLength(20);
        builder.Property(x => x.IdFrontCheckReason).HasColumnName("id_front_check_reason").HasMaxLength(30);
        builder.Property(x => x.IdBackCheckStatus).HasColumnName("id_back_check_status").HasMaxLength(20);
        builder.Property(x => x.IdBackCheckReason).HasColumnName("id_back_check_reason").HasMaxLength(30);
        builder.Ignore(x => x.PhotoChecks);

        // Épica #14777 (DDL 215) — prueba de vida: una foto por giro de cabeza + resultado informativo; NULL si no hubo.
        builder.Property(x => x.LifeRightPhotoPath).HasColumnName("life_right_photo_path").HasMaxLength(1000);
        builder.Property(x => x.LifeLeftPhotoPath).HasColumnName("life_left_photo_path").HasMaxLength(1000);
        builder.Property(x => x.LifeCheckStatus).HasColumnName("life_check_status").HasMaxLength(20);
        builder.Property(x => x.LifeCheckReason).HasColumnName("life_check_reason").HasMaxLength(30);
        builder.Ignore(x => x.LifeCheck);

        // HU #14301 — carta de identidad que FLIT emite al aprobar una validación manual (DDL 169). Propias de FLIT: no usan
        // certificate_hash (la serie de Kyverum que lee el sello del FUR).
        builder.Property(x => x.CartaSerie).HasColumnName("letter_series").HasMaxLength(60);
        builder.Property(x => x.CartaSha256).HasColumnName("letter_sha256").HasMaxLength(64);
        builder.Property(x => x.CartaPdfSha256).HasColumnName("letter_pdf_sha256").HasMaxLength(64);
        builder.Property(x => x.CartaPath).HasColumnName("letter_path");
        builder.Property(x => x.CartaGeneratedAt).HasColumnName("letter_generated_at");
        builder.HasIndex(x => new { x.TenantId, x.Status, x.ManualActivatedAt })
            .HasDatabaseName("ix_biometric_validations_manual_tab")
            .HasFilter("provider = 'manual'");

        // HU #10233 — Kyverum Verify.
        builder.Property(x => x.Provider).HasColumnName("provider").HasMaxLength(20).IsRequired().HasDefaultValue("mock");
        builder.Property(x => x.KyverumVerificationId).HasColumnName("kyverum_verification_id").HasMaxLength(200);
        // Bug #15020 — id de la verificación Kyverum cancelada por el flujo manual (DDL 218). Sin índice único: solo trazabilidad/recuperación.
        builder.Property(x => x.KyverumVerificationIdPrevious).HasColumnName("kyverum_verification_id_previous").HasMaxLength(200);
        builder.Property(x => x.CaptureUrl).HasColumnName("capture_url").HasMaxLength(2000);
        builder.Property(x => x.WebhookSecretEncrypted).HasColumnName("webhook_secret_encrypted").HasMaxLength(2000);
        builder.Property(x => x.ProviderStatus).HasColumnName("provider_status").HasMaxLength(40);
        builder.Property(x => x.ProviderPayload).HasColumnName("provider_payload").HasColumnType("jsonb");
        // HU #10488 — serie/hash del certificado biométrico (firmaSerie de Kyverum) que alimenta el sello del FUR.
        builder.Property(x => x.CertificateHash).HasColumnName("certificate_hash").HasMaxLength(200);

        // HU #10350 — fecha de fin de vigencia: columna NORMAL que estampa el código al aprobar
        // (validado_at + 30 días, medianoche Colombia). Los "días restantes" NO se persisten: se calculan
        // al leer. (Antes era mantenida por un trigger; se quitó para no meter lógica en la BD.)
        builder.Property(x => x.ValidUntil).HasColumnName("valid_until");

        // HU #13824 — vencimiento manual por Super Admin: instante y fin de vigencia previo (DDL 151). Los trámites ya fuera de
        // borrador conservan su firma hasta ese fin previo (BiometricRules.EsAprobadaVigenteParaTramite).
        builder.Property(x => x.ExpiredManuallyAt).HasColumnName("expired_manually_at");
        builder.Property(x => x.ValidUntilPrevious).HasColumnName("valid_until_previous");
        builder.HasIndex(x => x.TenantId)
            .HasDatabaseName("ix_biometric_validations_expired_manually")
            .HasFilter("expired_manually_at IS NOT NULL");

        builder.HasIndex(x => x.KyverumVerificationId)
            .IsUnique()
            .HasDatabaseName("uq_procedure_instance_biometric_validations_kyverum_verification_id")
            .HasFilter("kyverum_verification_id IS NOT NULL");

        // HU #10865 — person_id FK → tramites.persons (nullable para backcompat histórico).
        builder.Property(x => x.PersonId).HasColumnName("person_id");

        builder.HasIndex(x => new { x.TenantId, x.ProcedureInstanceId })
            .HasDatabaseName("ix_procedure_instance_biometric_validations_tenant_id_instance");

        builder.HasIndex(x => x.TokenHash)
            .IsUnique()
            .HasDatabaseName("uq_procedure_instance_biometric_validations_token_hash");

        // HU #10865 — índice FK person_id (checklist §A9; parcial sobre no-nulos).
        builder.HasIndex(x => x.PersonId)
            .HasDatabaseName("ix_procedure_instance_biometric_validations_person_id")
            .HasFilter("person_id IS NOT NULL");

        // HU #10865 — índice de cobertura para FindVigenteApprovedByDocumentAsync (CF-02).
        // Incluye standalone (procedure_instance_id IS NULL) — crítico para el reuso.
        builder.HasIndex(x => new { x.TenantId, x.DocumentType, x.DocumentNumber, x.Status, x.ValidUntil })
            .HasDatabaseName("ix_biometric_validations_vigente_approved")
            .HasFilter("status = 'aprobado' AND deleted_at IS NULL");

        // HU #10865 — ON DELETE CASCADE → SET NULL (protege validaciones standalone).
        builder.HasOne(x => x.ProcedureInstance)
            .WithMany(x => x.BiometricValidations)
            .HasForeignKey(x => x.ProcedureInstanceId)
            .OnDelete(DeleteBehavior.SetNull)
            .HasConstraintName("fk_procedure_instance_biometric_validations_procedure_instances");

        // HU #10865 — FK a persons. ON DELETE RESTRICT: no se elimina persona si tiene validaciones.
        builder.HasOne(x => x.Person)
            .WithMany(x => x.BiometricValidations)
            .HasForeignKey(x => x.PersonId)
            .OnDelete(DeleteBehavior.Restrict)
            .HasConstraintName("fk_procedure_instance_biometric_validations_persons");
    }
}
