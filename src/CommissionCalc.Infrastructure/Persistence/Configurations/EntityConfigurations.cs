using CommissionCalc.Domain.Auditing;
using CommissionCalc.Domain.Clawbacks;
using CommissionCalc.Domain.Deals;
using CommissionCalc.Domain.Periods;
using CommissionCalc.Domain.Plans;
using CommissionCalc.Domain.Reps;
using CommissionCalc.Domain.Statements;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace CommissionCalc.Infrastructure.Persistence.Configurations;

internal sealed class CommissionPlanConfiguration : IEntityTypeConfiguration<CommissionPlan>
{
    public void Configure(EntityTypeBuilder<CommissionPlan> builder)
    {
        builder.ToTable("CommissionPlans");
        builder.Property(p => p.Code).HasMaxLength(CommissionPlan.CodeMaxLength).IsRequired();
        builder.Property(p => p.Name).HasMaxLength(CommissionPlan.NameMaxLength).IsRequired();
        builder.Property(p => p.Method).HasConversion<string>().HasMaxLength(20);
        builder.Property(p => p.Status).HasConversion<string>().HasMaxLength(20);
        builder.Property(p => p.Tiers).HasJsonConversion().HasMaxLength(1000).IsRequired();
        builder.HasIndex(p => p.Code).IsUnique();
    }
}

internal sealed class SalesRepConfiguration : IEntityTypeConfiguration<SalesRep>
{
    public void Configure(EntityTypeBuilder<SalesRep> builder)
    {
        builder.ToTable("SalesReps");
        builder.Property(r => r.Code).HasMaxLength(SalesRep.CodeMaxLength).IsRequired();
        builder.Property(r => r.Name).HasMaxLength(SalesRep.NameMaxLength).IsRequired();
        builder.HasIndex(r => r.Code).IsUnique();
        builder.OwnsMany(r => r.Assignments, assignment =>
        {
            assignment.ToTable("PlanAssignments");
            assignment.WithOwner().HasForeignKey("SalesRepId");
            assignment.Property<int>("Id");
            assignment.HasKey("Id");
            assignment.Property(a => a.AssignedBy).HasMaxLength(AuditEntry.ActorMaxLength).IsRequired();
            assignment.HasOne<CommissionPlan>().WithMany().HasForeignKey(a => a.PlanId).OnDelete(DeleteBehavior.Restrict);
            assignment.HasIndex("SalesRepId", nameof(PlanAssignment.EffectiveFromStart)).IsUnique();
        });
        builder.Navigation(r => r.Assignments).UsePropertyAccessMode(PropertyAccessMode.Field);
    }
}

internal sealed class DealConfiguration : IEntityTypeConfiguration<Deal>
{
    public void Configure(EntityTypeBuilder<Deal> builder)
    {
        builder.ToTable("Deals");
        builder.Property(d => d.Reference).HasMaxLength(Deal.ReferenceMaxLength).IsRequired();
        builder.Property(d => d.Description).HasMaxLength(Deal.DescriptionMaxLength).IsRequired();
        builder.Property(d => d.Status).HasConversion<string>().HasMaxLength(20);
        builder.Property(d => d.VoidedBy).HasMaxLength(AuditEntry.ActorMaxLength);
        builder.Property(d => d.VoidReason).HasMaxLength(Deal.ReasonMaxLength);
        builder.HasIndex(d => d.Reference).IsUnique();
        builder.HasIndex(d => new { d.Status, d.CloseDate });
        builder.OwnsMany(d => d.Splits, split =>
        {
            split.ToTable("DealSplits");
            split.WithOwner().HasForeignKey("DealId");
            split.Property<int>("Id");
            split.HasKey("Id");
            split.HasOne<SalesRep>().WithMany().HasForeignKey(s => s.RepId).OnDelete(DeleteBehavior.Restrict);
            split.HasIndex("DealId", nameof(DealSplit.RepId)).IsUnique();
        });
        builder.OwnsMany(d => d.Refunds, refund =>
        {
            refund.ToTable("Refunds");
            refund.WithOwner().HasForeignKey("DealId");
            refund.HasKey(r => r.Id);
            refund.Property(r => r.Reason).HasMaxLength(Refund.ReasonMaxLength);
            refund.Property(r => r.RecordedBy).HasMaxLength(AuditEntry.ActorMaxLength).IsRequired();
        });
        builder.Navigation(d => d.Splits).UsePropertyAccessMode(PropertyAccessMode.Field);
        builder.Navigation(d => d.Refunds).UsePropertyAccessMode(PropertyAccessMode.Field);
    }
}

internal sealed class ClawbackConfiguration : IEntityTypeConfiguration<Clawback>
{
    public void Configure(EntityTypeBuilder<Clawback> builder)
    {
        builder.ToTable("Clawbacks");
        builder.Property(c => c.DealReference).HasMaxLength(Deal.ReferenceMaxLength).IsRequired();
        builder.HasOne<Deal>().WithMany().HasForeignKey(c => c.DealId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<SalesRep>().WithMany().HasForeignKey(c => c.RepId).OnDelete(DeleteBehavior.Restrict);
        builder.HasIndex(c => new { c.PeriodStart, c.RepId });
        builder.HasIndex(c => c.RefundId);
    }
}

internal sealed class CommissionPeriodConfiguration : IEntityTypeConfiguration<CommissionPeriod>
{
    public void Configure(EntityTypeBuilder<CommissionPeriod> builder)
    {
        builder.ToTable("CommissionPeriods");
        builder.Property(p => p.Status).HasConversion<string>().HasMaxLength(20);
        builder.Property(p => p.LastRunBy).HasMaxLength(AuditEntry.ActorMaxLength);
        builder.Property(p => p.LockedBy).HasMaxLength(AuditEntry.ActorMaxLength);
        builder.HasIndex(p => p.PeriodStart).IsUnique();
    }
}

internal sealed class CommissionStatementConfiguration : IEntityTypeConfiguration<CommissionStatement>
{
    public void Configure(EntityTypeBuilder<CommissionStatement> builder)
    {
        builder.ToTable("CommissionStatements");
        builder.Property(s => s.RepCode).HasMaxLength(SalesRep.CodeMaxLength).IsRequired();
        builder.Property(s => s.RepName).HasMaxLength(SalesRep.NameMaxLength).IsRequired();
        builder.Property(s => s.PlanCode).HasMaxLength(CommissionPlan.CodeMaxLength);
        builder.Property(s => s.Method).HasConversion<string>().HasMaxLength(20);
        builder.Property(s => s.Status).HasConversion<string>().HasMaxLength(20);
        builder.Property(s => s.Summary).HasMaxLength(CommissionStatement.SummaryMaxLength).IsRequired();
        builder.Property(s => s.Deals).HasJsonConversion().IsRequired();
        builder.Property(s => s.Tiers).HasJsonConversion().IsRequired();
        builder.Property(s => s.Clawbacks).HasJsonConversion().IsRequired();
        builder.HasOne<SalesRep>().WithMany().HasForeignKey(s => s.RepId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<CommissionPlan>().WithMany().HasForeignKey(s => s.PlanId).OnDelete(DeleteBehavior.Restrict);
        builder.HasIndex(s => new { s.PeriodStart, s.RepId }).IsUnique();
    }
}

internal sealed class AuditEntryConfiguration : IEntityTypeConfiguration<AuditEntry>
{
    public void Configure(EntityTypeBuilder<AuditEntry> builder)
    {
        builder.ToTable("AuditEntries");
        builder.Property(e => e.EntityType).HasMaxLength(AuditEntry.EntityTypeMaxLength).IsRequired();
        builder.Property(e => e.EntityId).HasMaxLength(50).IsRequired();
        builder.Property(e => e.Action).HasConversion<string>().HasMaxLength(20);
        builder.Property(e => e.Summary).HasMaxLength(AuditEntry.SummaryMaxLength).IsRequired();
        builder.Property(e => e.Changes).IsRequired();
        builder.Property(e => e.Actor).HasMaxLength(AuditEntry.ActorMaxLength).IsRequired();
        builder.HasIndex(e => new { e.EntityType, e.EntityId });
        builder.HasIndex(e => e.OccurredAt);
    }
}
