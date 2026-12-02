import { describe, expect, it } from "vitest";
import { paged } from "../../../src/application/common/paging.js";
import { summarize } from "../../../src/domain/auditing/audit-entry.js";
import { addDays, addMonths, dateOf, isDateOnly, lastOfMonth, startOfDay } from "../../../src/domain/common/dates.js";
import { BusinessRuleError, InvalidStatusTransitionError } from "../../../src/domain/common/errors.js";
import { Guard } from "../../../src/domain/common/guard.js";
import { hasAtMostDecimals, round, sum } from "../../../src/domain/common/numbers.js";
import { StatusTransitions } from "../../../src/domain/common/status-transitions.js";
import { containsPattern, escapeLike } from "../../../src/infrastructure/persistence/repository.js";

describe("rounding", () => {
  it.each([
    [1.005, 2, 1.01],
    [2.675, 2, 2.68],
    [1.004, 2, 1],
    [-1.005, 2, -1.01],
    [0.125, 2, 0.13],
    [9.5238095, 2, 9.52],
    [97.895, 2, 97.9],
    [0.05, 1, 0.1],
    [-0.004, 2, 0],
  ])("rounds %d to %d decimals, half away from zero, as %d", (value, decimals, expected) => {
    expect(round(value, decimals)).toBe(expected);
  });

  it("adds amounts without binary noise", () => {
    expect(sum([0.1, 0.2])).toBe(0.3);
    expect(sum([1_000_000.01, 0.02, 0.03])).toBe(1_000_000.06);
  });

  it("counts decimals", () => {
    expect(hasAtMostDecimals(12.5, 2)).toBe(true);
    expect(hasAtMostDecimals(12.505, 2)).toBe(false);
    expect(hasAtMostDecimals(Number.NaN, 2)).toBe(false);
  });
});

describe("dates", () => {
  it("are checked as real calendar dates", () => {
    expect(isDateOnly("2028-02-29")).toBe(true);
    expect(isDateOnly("2026-02-29")).toBe(false);
    expect(isDateOnly("2026-3-1")).toBe(false);
  });

  it("move by days across months and years", () => {
    expect(addDays("2026-02-27", 3)).toBe("2026-03-02");
    expect(addDays("2026-12-31", 1)).toBe("2027-01-01");
    expect(addDays("2026-03-16", -30)).toBe("2026-02-14");
  });

  it("move by months, keeping to the end of shorter months", () => {
    expect(addMonths("2026-01-31", 1)).toBe("2026-02-28");
    expect(addMonths("2026-03-01", -3)).toBe("2025-12-01");
    expect(lastOfMonth("2028-02-10")).toBe("2028-02-29");
  });

  it("are taken from moments in UTC", () => {
    expect(dateOf(new Date("2026-03-16T23:59:59.999Z"))).toBe("2026-03-16");
    expect(startOfDay("2026-03-16").toISOString()).toBe("2026-03-16T00:00:00.000Z");
  });
});

describe("status transitions", () => {
  const statuses = ["Draft", "Open", "Closed", "Cancelled"] as const;
  const transitions = new StatusTransitions<(typeof statuses)[number]>("Order", statuses)
    .allow("Draft", "Open", "Cancelled")
    .allow("Open", "Closed", "Cancelled");

  it("list the allowed moves in declared order", () => {
    expect(transitions.allowedFrom("Draft")).toEqual(["Open", "Cancelled"]);
    expect(transitions.allowedFrom("Closed")).toEqual([]);
    expect(transitions.isFinal("Cancelled")).toBe(true);
  });

  it("reject any other move", () => {
    expect(() => transitions.ensureCanTransition("Draft", "Open")).not.toThrow();
    const error = (() => {
      try {
        transitions.ensureCanTransition("Closed", "Open");
      } catch (caught) {
        return caught;
      }
      return undefined;
    })();
    expect(error).toBeInstanceOf(InvalidStatusTransitionError);
    expect((error as InvalidStatusTransitionError).message).toBe("Order cannot move from Closed to Open.");
    expect((error as InvalidStatusTransitionError).code).toBe("invalid_status_transition");
  });
});

describe("guards", () => {
  it("trim text and upper-case codes", () => {
    expect(Guard.text("  Sales Rep 001 ", "Name", 20)).toBe("Sales Rep 001");
    expect(Guard.code(" std-2026 ", "Code", 20)).toBe("STD-2026");
    expect(Guard.optionalText("   ", "Notes", 20)).toBeNull();
  });

  it.each([
    [() => Guard.text(" ", "Name", 20), "required", "Name is required."],
    [() => Guard.text("x".repeat(21), "Name", 20), "too_long", "Name must be at most 20 characters."],
    [() => Guard.code("STD 2026", "Code", 20), "invalid_code", "Code can only contain letters, digits and dashes."],
  ])("raise a coded rule error %#", (act, code, message) => {
    expect(act).toThrow(BusinessRuleError);
    expect(act).toThrow(message);
    try {
      act();
    } catch (error) {
      expect((error as BusinessRuleError).code).toBe(code);
    }
  });
});

describe("paging and search", () => {
  it("works out the pages", () => {
    expect(paged([1, 2], 1, 2, 5)).toEqual({ items: [1, 2], page: 1, pageSize: 2, totalCount: 5, totalPages: 3, hasPreviousPage: false, hasNextPage: true });
    expect(paged([], 1, 20, 0)).toMatchObject({ totalPages: 0, hasNextPage: false });
  });

  it("takes wildcards in a search literally", () => {
    expect(escapeLike("50%_off\\")).toBe("50\\%\\_off\\\\");
    expect(containsPattern("  renewal ")).toBe("%renewal%");
  });
});

describe("audit summaries", () => {
  it("describe what happened", () => {
    expect(summarize("CommissionPlan", "Created", { code: "STD" })).toBe("CommissionPlan created");
    expect(summarize("DealSplit", "Deleted", {})).toBe("DealSplit deleted");
    expect(summarize("CommissionPlan", "Updated", { status: { from: "Draft", to: "Active" }, activatedAt: { from: null, to: "x" } })).toBe(
      "Status changed from Draft to Active",
    );
    expect(summarize("SalesRep", "Updated", { isActive: { from: true, to: false } })).toBe("SalesRep deactivated");
    expect(summarize("CommissionPeriod", "Updated", { needsRerun: { from: false, to: true }, runCount: { from: 1, to: 2 } })).toBe("Changed needsRerun, runCount");
  });
});
