using FinMate.Domain.Entities;
using FinMate.Domain.Enums;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace FinMate.Infrastructure.Persistence.Configurations;

/// <summary>Phase 98 (D5). <c>user_id</c> cố ý không có khoá ngoại: dòng phải sống qua xoá cứng.</summary>
public class DataSubjectRequestConfiguration : IEntityTypeConfiguration<DataSubjectRequest>
{
    // Tên trong CHECK / bộ lọc chỉ mục dựng từ enum bằng cùng hàm với value converter, nên không có chuỗi trạng thái viết tay (review PR #43).
    private static readonly string Open = GroupColumns.SnakeCase(nameof(DataSubjectRequestStatus.Open));
    private static readonly string Access = GroupColumns.SnakeCase(nameof(DataSubjectRequestType.Access));
    private static readonly string Erasure = GroupColumns.SnakeCase(nameof(DataSubjectRequestType.Erasure));
    private static readonly string TicketSource = GroupColumns.SnakeCase(nameof(DataSubjectRequestSource.Ticket));

    public void Configure(EntityTypeBuilder<DataSubjectRequest> builder)
    {
        ConfigureIndexesAndChecks(builder);
        ConfigureColumns(builder);
        ConfigureRelationships(builder);
    }

    private static void ConfigureColumns(EntityTypeBuilder<DataSubjectRequest> builder)
    {
        builder.HasKey(r => r.Id);
        builder.Property(r => r.Id).HasColumnName("id").HasDefaultValueSql("gen_random_uuid()");
        builder.Property(r => r.UserId).HasColumnName("user_id");
        builder.Property(r => r.Type).HasColumnName("type").HasConversion(GroupColumns.Converter<DataSubjectRequestType>()).HasMaxLength(20).IsRequired();
        builder.Property(r => r.Source).HasColumnName("source").HasConversion(GroupColumns.Converter<DataSubjectRequestSource>()).HasMaxLength(20).IsRequired();
        builder.Property(r => r.Status).HasColumnName("status").HasConversion(GroupColumns.Converter<DataSubjectRequestStatus>()).HasMaxLength(20).IsRequired();
        builder.Property(r => r.Outcome).HasColumnName("outcome").HasConversion(GroupColumns.Converter<DataSubjectRequestOutcome>()).HasMaxLength(30);
        builder.Property(r => r.ReceivedAt).HasColumnName("received_at").IsRequired();
        builder.Property(r => r.AckDueAt).HasColumnName("ack_due_at");
        builder.Property(r => r.AcknowledgedAt).HasColumnName("acknowledged_at");
        builder.Property(r => r.CompleteDueAt).HasColumnName("complete_due_at").IsRequired();
        builder.Property(r => r.CompletedAt).HasColumnName("completed_at");
        builder.Property(r => r.RuleSnapshot).HasColumnName("rule_snapshot").HasColumnType("jsonb").IsRequired();
        builder.Property(r => r.AssigneeUserId).HasColumnName("assignee_user_id");
        builder.Property(r => r.CreatedByUserId).HasColumnName("created_by_user_id");
        builder.Property(r => r.TicketId).HasColumnName("ticket_id");
        builder.Property(r => r.DeletionRequestId).HasColumnName("deletion_request_id");
        builder.Property(r => r.ExportId).HasColumnName("export_id");
        builder.Property(r => r.AckDueSoonNotifiedAt).HasColumnName("ack_due_soon_notified_at");
        builder.Property(r => r.AckOverdueNotifiedAt).HasColumnName("ack_overdue_notified_at");
        builder.Property(r => r.CompleteDueSoonNotifiedAt).HasColumnName("complete_due_soon_notified_at");
        builder.Property(r => r.CompleteOverdueNotifiedAt).HasColumnName("complete_overdue_notified_at");
        builder.Property(r => r.AlertLeaseUntil).HasColumnName("alert_lease_until");
        builder.Property(r => r.CreatedAt).HasColumnName("created_at").IsRequired();
        builder.Property(r => r.UpdatedAt).HasColumnName("updated_at").IsRequired();

        // Hai nhân viên nhận cùng một yêu cầu: người sau nhận 409.
        builder.Property<uint>("xmin").IsRowVersion();
    }

    private static void ConfigureRelationships(EntityTypeBuilder<DataSubjectRequest> builder)
    {
        builder.HasOne<User>().WithMany().HasForeignKey(r => r.AssigneeUserId).OnDelete(DeleteBehavior.SetNull);
        builder.HasOne<User>().WithMany().HasForeignKey(r => r.CreatedByUserId).OnDelete(DeleteBehavior.SetNull);
        builder.HasOne<SupportTicket>().WithMany().HasForeignKey(r => r.TicketId).OnDelete(DeleteBehavior.SetNull);
        builder.HasOne<DataDeletionRequest>().WithMany().HasForeignKey(r => r.DeletionRequestId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<PersonalDataExport>().WithMany().HasForeignKey(r => r.ExportId).OnDelete(DeleteBehavior.SetNull);
    }

    private static void ConfigureIndexesAndChecks(EntityTypeBuilder<DataSubjectRequest> builder)
    {
        builder.ToTable("data_subject_requests", t =>
        {
            t.HasCheckConstraint("ck_data_subject_requests_type", GroupColumns.CheckIn<DataSubjectRequestType>("type"));
            t.HasCheckConstraint("ck_data_subject_requests_source", GroupColumns.CheckIn<DataSubjectRequestSource>("source"));
            t.HasCheckConstraint("ck_data_subject_requests_status", GroupColumns.CheckIn<DataSubjectRequestStatus>("status"));
            t.HasCheckConstraint("ck_data_subject_requests_outcome", $"outcome IS NULL OR {GroupColumns.CheckIn<DataSubjectRequestOutcome>("outcome")}");
            t.HasCheckConstraint("ck_data_subject_requests_closed", $"(status = '{Open}') = (completed_at IS NULL)");
            t.HasCheckConstraint("ck_data_subject_requests_outcome_when_closed", $"(status = '{Open}') = (outcome IS NULL)");
        });

        builder.HasIndex(r => r.DeletionRequestId).IsUnique().HasFilter("deletion_request_id IS NOT NULL")
            .HasDatabaseName("ux_data_subject_requests_deletion_request");
        builder.HasIndex(r => r.ExportId).HasFilter("export_id IS NOT NULL").HasDatabaseName("ix_data_subject_requests_export");
        builder.HasIndex(r => r.TicketId).HasFilter("ticket_id IS NOT NULL").HasDatabaseName("ix_data_subject_requests_ticket");

        // D5: một dòng mở mỗi loại mỗi khách cho cung cấp và xoá; xuất lại hay xin xoá lại thì gắn vào dòng đang mở.
        builder.HasIndex(r => new { r.UserId, r.Type }).IsUnique().HasFilter($"status = '{Open}' AND user_id IS NOT NULL AND type IN ('{Access}','{Erasure}')")
            .HasDatabaseName("ux_data_subject_requests_user_open");
        // Issue 8: một dòng mở nguồn ticket mỗi khách, kể cả khi hai ticket tạo cùng lúc.
        builder.HasIndex(r => r.UserId).IsUnique().HasFilter($"status = '{Open}' AND source = '{TicketSource}' AND user_id IS NOT NULL")
            .HasDatabaseName(Repositories.DataSubjectRequestRepository.OpenTicketRowIndex);
        builder.HasIndex(r => new { r.Status, r.CompleteDueAt }).HasDatabaseName("ix_data_subject_requests_status_due");
        builder.HasIndex(r => new { r.UserId, r.ReceivedAt }).HasDatabaseName("ix_data_subject_requests_user_received");
    }
}

public class DataSubjectRequestEventConfiguration : IEntityTypeConfiguration<DataSubjectRequestEvent>
{
    public void Configure(EntityTypeBuilder<DataSubjectRequestEvent> builder)
    {
        builder.ToTable("data_subject_request_events", t =>
            t.HasCheckConstraint("ck_data_subject_request_events_kind", GroupColumns.CheckIn<DataSubjectRequestEventKind>("kind")));

        builder.HasKey(e => e.Id);
        builder.Property(e => e.Id).HasColumnName("id").HasDefaultValueSql("gen_random_uuid()");
        builder.Property(e => e.RequestId).HasColumnName("request_id").IsRequired();
        builder.Property(e => e.Kind).HasColumnName("kind").HasConversion(GroupColumns.Converter<DataSubjectRequestEventKind>()).HasMaxLength(20).IsRequired();
        builder.Property(e => e.ActorUserId).HasColumnName("actor_user_id");
        builder.Property(e => e.At).HasColumnName("at").IsRequired();
        builder.Property(e => e.Detail).HasColumnName("detail").HasColumnType("jsonb");

        builder.HasOne<DataSubjectRequest>().WithMany().HasForeignKey(e => e.RequestId).OnDelete(DeleteBehavior.Cascade);
        builder.HasOne<User>().WithMany().HasForeignKey(e => e.ActorUserId).OnDelete(DeleteBehavior.SetNull);
        builder.HasIndex(e => new { e.RequestId, e.At }).HasDatabaseName("ix_data_subject_request_events_request_at");
    }
}
