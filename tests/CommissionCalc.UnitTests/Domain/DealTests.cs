using CommissionCalc.Domain.Common;
using CommissionCalc.Domain.Deals;
using static CommissionCalc.UnitTests.TestData;

namespace CommissionCalc.UnitTests.Domain;

public class DealSplitsTests
{
    private static readonly Dictionary<int, CommissionCalc.Domain.Reps.SalesRep> Team = Reps(Rep(1), Rep(2), Rep(3));

    [Fact]
    public void Shares_adding_up_to_100_are_accepted() =>
        Assert.Equal(3, DealSplits.Validate([new(1, 50), new(2, 30.5m), new(3, 19.5m)], Team).Count);

    [Fact]
    public void Shares_must_add_up_to_exactly_100()
    {
        var exception = Assert.Throws<BusinessRuleException>(() => DealSplits.Validate([new(1, 60), new(2, 30)], Team));

        Assert.Equal(("split_not_100", "The shares add up to 90%; they must add up to 100%."), (exception.Code, exception.Message));
        Assert.Equal("split_not_100", CodeOf(() => DealSplits.Validate([new(1, 60), new(2, 40.01m)], Team)));
    }

    [Fact]
    public void A_deal_is_split_between_one_and_five_reps()
    {
        var six = Enumerable.Range(1, 6).Select(i => Rep(i)).ToArray();

        Assert.Equal("invalid_split", CodeOf(() => DealSplits.Validate([], Team)));
        Assert.Equal("invalid_split", CodeOf(() => DealSplits.Validate(six.Select(r => new SplitShare(r.Id, 100m / 6)).ToList(), Reps(six))));
    }

    [Fact]
    public void A_rep_is_named_once()
    {
        var exception = Assert.Throws<BusinessRuleException>(() => DealSplits.Validate([new(1, 50), new(1, 50)], Team));

        Assert.Equal(("duplicate_split_rep", "Rep R-001 is named more than once in the split."), (exception.Code, exception.Message));
    }

    [Fact]
    public void An_unknown_rep_is_not_found() =>
        Assert.Throws<NotFoundException>(() => DealSplits.Validate([new(9, 100)], Team));

    [Theory]
    [InlineData(0)]
    [InlineData(-10)]
    [InlineData(100.5)]
    [InlineData(33.333)]
    public void Each_share_is_a_percentage_above_zero(decimal share) =>
        Assert.Equal("invalid_percentage", CodeOf(() => DealSplits.Validate([new(1, share), new(2, 100 - share)], Team)));

    [Fact]
    public void An_inactive_rep_cannot_be_given_a_new_deal()
    {
        var left = Rep(4);
        left.Deactivate();

        Assert.Equal("rep_inactive", CodeOf(() => DealSplits.Validate([new(4, 100)], Reps(left))));
        Assert.Single(DealSplits.Validate([new(4, 100)], Reps(left), new HashSet<int> { 4 }));
    }

    [Fact]
    public void Dividing_gives_the_last_share_what_rounding_leaves()
    {
        var parts = DealSplits.Divide(100m, [33.33m, 33.33m, 33.34m]);

        Assert.Equal([33.33m, 33.33m, 33.34m], parts);
        Assert.Equal([3.33m, 3.33m, 3.34m], DealSplits.Divide(10m, [33.33m, 33.33m, 33.34m]));
        Assert.Equal(0.01m, DealSplits.Divide(0.01m, [50m, 50m]).Sum());
    }

    [Theory]
    [InlineData(30_000, 60, 18_000, 12_000)]
    [InlineData(10_000.01, 50, 5_000.01, 5_000.00)]
    [InlineData(0, 70, 0, 0)]
    public void Two_way_splits_always_add_up(decimal amount, decimal first, decimal firstPart, decimal secondPart) =>
        Assert.Equal([firstPart, secondPart], DealSplits.Divide(amount, [first, 100 - first]));
}

public class DealTests
{
    private static readonly CommissionCalc.Domain.Reps.SalesRep Ann = Rep(1);
    private static readonly CommissionCalc.Domain.Reps.SalesRep Ben = Rep(2);

    [Fact]
    public void A_new_deal_is_booked_in_the_month_it_closed()
    {
        var deal = Deal(1, 30_000m, Day(February, 10), (Ann, 60), (Ben, 40));

        Assert.Equal((DealStatus.Booked, February, 30_000m), (deal.Status, deal.Period, deal.CommissionableAmount));
        Assert.Equal([(1, 60m, 18_000m), (2, 40m, 12_000m)], deal.Credits());
        Assert.Equal([DealStatus.Voided], deal.AllowedTransitions);
    }

    [Fact]
    public void A_deal_cannot_close_in_the_future()
    {
        var exception = Assert.Throws<BusinessRuleException>(() => Deal(1, 1_000m, Today.AddDays(1), (Ann, 100)));

        Assert.Equal("close_date_in_future", exception.Code);
        Assert.Equal(Today, Deal(2, 1_000m, Today, (Ann, 100)).CloseDate);
    }

    [Fact]
    public void The_amount_is_checked() =>
        Assert.Equal("invalid_amount", CodeOf(() => Deal(1, 0m, Today, (Ann, 100))));

    [Fact]
    public void A_booked_deal_can_be_changed_and_moved()
    {
        var deal = Deal(1, 30_000m, Day(February, 10), (Ann, 100));

        deal.Change(new DealDetails("Renamed", 32_000m, Day(March, 2), [new SplitShare(2, 100)]), Reps(Ben), Today);

        Assert.Equal(("Renamed", 32_000m, March), (deal.Description, deal.Amount, deal.Period));
        Assert.Equal(2, Assert.Single(deal.Splits).RepId);
    }

    [Fact]
    public void A_rep_who_left_can_stay_on_a_deal_being_changed()
    {
        var left = Rep(3);
        var deal = Deal(1, 10_000m, Day(March, 2), (left, 50), (Ann, 50));
        left.Deactivate();

        deal.Change(new DealDetails("Deal", 12_000m, Day(March, 2), [new SplitShare(3, 50), new SplitShare(1, 50)]), Reps(left, Ann), Today);

        Assert.Equal(12_000m, deal.Amount);
    }

    [Fact]
    public void A_voided_deal_cannot_change_or_be_refunded()
    {
        var deal = Deal(1, 30_000m, Day(March, 2), (Ann, 100));

        deal.Void("user1", " Entered twice ", Now);

        Assert.Equal((DealStatus.Voided, "user1", "Entered twice"), (deal.Status, deal.VoidedBy, deal.VoidReason));
        Assert.Equal("deal_voided", CodeOf(() => deal.Change(Details(1_000m, Today, (Ann, 100)), Reps(Ann), Today)));
        Assert.Equal("deal_voided", CodeOf(() => deal.RecordRefund(10m, Today, null, false, Today, "user1", Now)));
        Assert.IsType<InvalidStatusTransitionException>(Assert.ThrowsAny<DomainException>(() => deal.Void("user1", null, Now)));
    }

    [Fact]
    public void A_refund_before_the_lock_lowers_the_commissionable_amount()
    {
        var deal = Deal(1, 16_000m, Day(February, 8), (Ann, 50), (Ben, 50));

        var refund = deal.RecordRefund(4_000m, Day(February, 20), "Seats returned", dealPeriodLocked: false, Today, "user1", Now);

        Assert.False(refund.CreatesClawback);
        Assert.Equal((4_000m, 12_000m, 12_000m), (deal.RefundedAmount, deal.RemainingAmount, deal.CommissionableAmount));
        Assert.Equal([6_000m, 6_000m], deal.Credits().Select(c => c.Credited));
    }

    [Fact]
    public void A_refund_after_the_lock_leaves_the_commissionable_amount_alone()
    {
        var deal = Deal(1, 30_000m, Day(January, 10), (Ann, 100));

        var refund = deal.RecordRefund(5_000m, Day(February, 6), null, dealPeriodLocked: true, Today, "user1", Now);

        Assert.True(refund.CreatesClawback);
        Assert.Equal((5_000m, 25_000m, 30_000m), (deal.RefundedAmount, deal.RemainingAmount, deal.CommissionableAmount));
    }

    [Fact]
    public void Refunds_cannot_exceed_what_is_left_of_the_deal()
    {
        var deal = Deal(1, 10_000m, Day(March, 2), (Ann, 100));
        deal.RecordRefund(6_000m, Today, null, false, Today, "user1", Now);

        var exception = Assert.Throws<BusinessRuleException>(() => deal.RecordRefund(4_000.01m, Today, null, false, Today, "user1", Now));

        Assert.Equal(("refund_exceeds_deal", "Only 4,000.00 of deal D-1 is left to refund."), (exception.Code, exception.Message));
        deal.RecordRefund(4_000m, Today, null, false, Today, "user1", Now);
        Assert.Equal(0m, deal.RemainingAmount);
    }

    [Fact]
    public void A_refund_is_dated_between_the_close_date_and_today()
    {
        var deal = Deal(1, 10_000m, Day(March, 5), (Ann, 100));

        Assert.Equal("refund_before_close", CodeOf(() => deal.RecordRefund(10m, Day(March, 4), null, false, Today, "user1", Now)));
        Assert.Equal("refund_in_future", CodeOf(() => deal.RecordRefund(10m, Today.AddDays(1), null, false, Today, "user1", Now)));
        Assert.Equal("invalid_amount", CodeOf(() => deal.RecordRefund(0m, Today, null, false, Today, "user1", Now)));
    }

    [Fact]
    public void A_deal_with_refunds_can_no_longer_change_or_be_voided()
    {
        var deal = Deal(1, 10_000m, Day(March, 5), (Ann, 100));
        deal.RecordRefund(100m, Today, null, false, Today, "user1", Now);

        Assert.Equal("deal_has_refunds", CodeOf(() => deal.Change(Details(9_000m, Today, (Ann, 100)), Reps(Ann), Today)));
        Assert.Equal("deal_has_refunds", CodeOf(() => deal.Void("user1", null, Now)));
    }

    [Fact]
    public void References_are_codes()
    {
        Assert.Equal("D-77", new Deal(" d-77 ", Details(1m, Today, (Ann, 100)), Reps(Ann), Today, Now).Reference);
        Assert.Equal("invalid_code", CodeOf(() => _ = new Deal("D 77", Details(1m, Today, (Ann, 100)), Reps(Ann), Today, Now)));
    }
}
