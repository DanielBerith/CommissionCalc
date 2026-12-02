using CommissionCalc.Domain.Common;
using CommissionCalc.Domain.Periods;
using static CommissionCalc.UnitTests.TestData;

namespace CommissionCalc.UnitTests.Domain;

public class CommissionPeriodTests
{
    private static CommissionPeriod Calculated(SalesPeriod period)
    {
        var record = WithId(new CommissionPeriod(period, Now), 7);
        record.RecordRun(3, 1_000m, 50m, Today, "user1", Now);
        record.DequeueDomainEvents();
        return record;
    }

    [Fact]
    public void A_new_period_is_open_and_not_run()
    {
        var record = new CommissionPeriod(February, Now);

        Assert.Equal((PeriodStatus.Open, 0, false), (record.Status, record.RunCount, record.NeedsRerun));
        Assert.Equal([PeriodStatus.Calculated], record.AllowedTransitions);
        Assert.Equal(new DateOnly(2026, 2, 1), record.PeriodStart);
    }

    [Fact]
    public void A_run_records_its_totals_and_raises_period_calculated()
    {
        var record = WithId(new CommissionPeriod(February, Now), 7);

        record.RecordRun(4, 2_850m, 236.70m, Today, "user1", Now);

        Assert.Equal((PeriodStatus.Calculated, 1, 4, 2_850m, 236.70m, "user1"), (record.Status, record.RunCount, record.StatementCount, record.TotalCommission, record.TotalClawbacks, record.LastRunBy));
        var calculated = Assert.IsType<PeriodCalculated>(Assert.Single(record.DequeueDomainEvents()));
        Assert.Equal(new PeriodCalculated(7, "2026-02", 1, 4, 2_850m, 236.70m, "user1", Now), calculated);
    }

    [Fact]
    public void A_month_can_be_run_again_until_it_is_locked()
    {
        var record = Calculated(February);

        record.RecordRun(5, 1_200m, 0m, Today, "user2", Now.AddHours(1));

        Assert.Equal((2, 5, 1_200m, "user2"), (record.RunCount, record.StatementCount, record.TotalCommission, record.LastRunBy));
        Assert.Equal(2, Assert.IsType<PeriodCalculated>(Assert.Single(record.DequeueDomainEvents())).RunNumber);
    }

    [Fact]
    public void The_current_month_can_be_run_but_not_a_future_one()
    {
        WithId(new CommissionPeriod(March, Now), 1).RecordRun(0, 0m, 0m, Today, "user1", Now);
        var next = new CommissionPeriod(new SalesPeriod(2026, 4), Now);

        var exception = Assert.Throws<BusinessRuleException>(() => next.RecordRun(0, 0m, 0m, Today, "user1", Now));

        Assert.Equal(("period_not_started", "Period 2026-04 has not started yet."), (exception.Code, exception.Message));
        Assert.False(next.HasDomainEvents);
    }

    [Fact]
    public void A_change_marks_a_calculated_month_as_needing_another_run()
    {
        var open = new CommissionPeriod(February, Now);
        var calculated = Calculated(January);

        open.MarkChanged();
        calculated.MarkChanged();

        Assert.False(open.NeedsRerun);
        Assert.True(calculated.NeedsRerun);
        calculated.RecordRun(3, 1_000m, 0m, Today, "user1", Now);
        Assert.False(calculated.NeedsRerun);
    }

    [Fact]
    public void A_locked_month_takes_no_changes_and_no_runs()
    {
        var record = Calculated(February);
        record.Lock(Today, null, "user1", Now);

        Assert.Equal("period_locked", CodeOf(record.MarkChanged));
        var exception = Assert.Throws<InvalidStatusTransitionException>(() => record.RecordRun(1, 1m, 0m, Today, "user1", Now));
        Assert.Equal("Commission period cannot move from Locked to Calculated.", exception.Message);
    }

    [Fact]
    public void Locking_makes_the_month_final_and_raises_period_locked()
    {
        var record = Calculated(February);

        record.Lock(Today, null, "user2", Now);

        Assert.Equal((PeriodStatus.Locked, "user2", Now), (record.Status, record.LockedBy, record.LockedAt));
        Assert.Empty(record.AllowedTransitions);
        Assert.Equal(new PeriodLocked(7, "2026-02", 1_000m, 50m, "user2", Now), Assert.Single(record.DequeueDomainEvents()));
    }

    [Fact]
    public void A_month_that_was_never_run_cannot_be_locked()
    {
        var record = new CommissionPeriod(February, Now);

        var exception = Assert.Throws<InvalidStatusTransitionException>(() => record.Lock(Today, null, "user1", Now));

        Assert.Equal(("Open", "Locked"), (exception.From, exception.To));
    }

    [Fact]
    public void A_month_is_locked_only_after_it_ends()
    {
        var record = Calculated(March);

        var exception = Assert.Throws<BusinessRuleException>(() => record.Lock(Today, null, "user1", Now));

        Assert.Equal(("period_not_ended", "Period 2026-03 runs until 2026-03-31 and can only be locked after it ends."), (exception.Code, exception.Message));
        Assert.Equal("period_not_ended", CodeOf(() => record.Lock(new DateOnly(2026, 3, 31), null, "user1", Now)));
        record.Lock(new DateOnly(2026, 4, 1), null, "user1", Now);
    }

    [Fact]
    public void A_month_changed_since_its_last_run_must_be_run_again_before_locking()
    {
        var record = Calculated(February);
        record.MarkChanged();

        Assert.Equal("period_needs_rerun", CodeOf(() => record.Lock(Today, null, "user1", Now)));
        Assert.Equal(PeriodStatus.Calculated, record.Status);
    }

    [Fact]
    public void Months_are_locked_in_order()
    {
        var record = Calculated(February);

        var exception = Assert.Throws<BusinessRuleException>(() => record.Lock(Today, January, "user1", Now));

        Assert.Equal(("earlier_period_unlocked", "Period 2026-01 has commission activity and must be locked before 2026-02."), (exception.Code, exception.Message));
    }

    [Fact]
    public void A_month_up_to_the_last_locked_one_is_closed()
    {
        CommissionPeriod.EnsureOpen(March, February);
        CommissionPeriod.EnsureOpen(January, null);

        var same = Assert.Throws<BusinessRuleException>(() => CommissionPeriod.EnsureOpen(February, February));
        var earlier = Assert.Throws<BusinessRuleException>(() => CommissionPeriod.EnsureOpen(January, February));

        Assert.Equal("Period 2026-02 is locked; deals, refunds and plans in it can no longer change.", same.Message);
        Assert.Equal("Period 2026-01 comes before the locked period 2026-02; deals, refunds and plans in it can no longer change.", earlier.Message);
        Assert.Equal(["period_locked", "period_locked"], new[] { same.Code, earlier.Code });
    }
}
