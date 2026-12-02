using CommissionCalc.Domain.Common;
using CommissionCalc.Domain.Plans;
using CommissionCalc.Domain.Reps;
using static CommissionCalc.UnitTests.TestData;

namespace CommissionCalc.UnitTests.Domain;

public class SalesRepTests
{
    [Fact]
    public void A_new_rep_is_active_without_a_plan()
    {
        var rep = new SalesRep(" r-001 ", " Sales Rep 001 ", Now);

        Assert.Equal(("R-001", "Sales Rep 001", true), (rep.Code, rep.Name, rep.IsActive));
        Assert.Null(rep.PlanFor(March));
    }

    [Fact]
    public void A_plan_applies_from_its_month_onwards()
    {
        var rep = Rep(1, Standard(), February);

        Assert.Null(rep.PlanFor(January));
        Assert.Equal(1, rep.PlanFor(February));
        Assert.Equal(1, rep.PlanFor(new SalesPeriod(2027, 6)));
    }

    [Fact]
    public void A_later_assignment_takes_over_from_its_month()
    {
        var rep = Rep(1, Standard(1), January);

        rep.AssignPlan(Senior(2), March, null, "user2", Now);

        Assert.Equal([1, 1, 2], new[] { January, February, March }.Select(m => rep.PlanFor(m)));
        Assert.Equal([January, March], rep.Assignments.Select(a => a.EffectiveFrom));
        Assert.Equal("user2", rep.Assignments[1].AssignedBy);
    }

    [Fact]
    public void An_assignment_made_for_an_earlier_month_is_kept_in_order()
    {
        var rep = Rep(1, Senior(2), March);

        rep.AssignPlan(Standard(1), January, null, "user1", Now);

        Assert.Equal([January, March], rep.Assignments.Select(a => a.EffectiveFrom));
        Assert.Equal(1, rep.PlanFor(February));
    }

    [Fact]
    public void Assigning_again_for_the_same_month_replaces_that_assignment()
    {
        var rep = Rep(1, Standard(1), March);

        rep.AssignPlan(Senior(2), March, null, "user1", Now);

        Assert.Equal(2, Assert.Single(rep.Assignments).PlanId);
    }

    [Fact]
    public void Assigning_the_plan_already_in_force_is_refused()
    {
        var rep = Rep(1, Standard(1), January);

        var exception = Assert.Throws<BusinessRuleException>(() => rep.AssignPlan(Standard(1), March, null, "user1", Now));

        Assert.Equal(("plan_already_assigned", "R-001 is already on plan STD in 2026-03."), (exception.Code, exception.Message));
    }

    [Fact]
    public void Only_active_plans_can_be_assigned()
    {
        var rep = Rep(1);
        var retired = Senior();
        retired.Retire(Now);

        Assert.Equal("plan_not_active", CodeOf(() => rep.AssignPlan(Draft(3, "NEXT", TierMethod.Marginal, (0, 3)), March, null, "user1", Now)));
        Assert.Equal("plan_not_active", CodeOf(() => rep.AssignPlan(retired, March, null, "user1", Now)));
    }

    [Fact]
    public void A_plan_cannot_take_effect_in_a_locked_month()
    {
        var rep = Rep(1);

        var exception = Assert.Throws<BusinessRuleException>(() => rep.AssignPlan(Standard(), February, February, "user1", Now));

        Assert.Equal("assignment_in_locked_period", exception.Code);
        Assert.Equal("Period 2026-02 is locked; a new plan can take effect from 2026-03 at the earliest.", exception.Message);
        rep.AssignPlan(Standard(), March, February, "user1", Now);
    }

    [Fact]
    public void A_rep_is_deactivated_and_activated_once_each()
    {
        var rep = Rep(1);

        rep.Deactivate();
        Assert.Equal("rep_already_inactive", CodeOf(rep.Deactivate));
        rep.Activate();

        Assert.True(rep.IsActive);
        Assert.Equal("rep_already_active", CodeOf(rep.Activate));
    }

    [Fact]
    public void Renaming_trims_and_checks_the_name()
    {
        var rep = Rep(1);

        rep.Rename("  Sales Rep 101 ");

        Assert.Equal("Sales Rep 101", rep.Name);
        Assert.Equal("required", CodeOf(() => rep.Rename(" ")));
        Assert.Equal("too_long", CodeOf(() => rep.Rename(new string('x', SalesRep.NameMaxLength + 1))));
    }
}
