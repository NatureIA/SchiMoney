using Atlas.Domain;

namespace Atlas.Services;

// One original transaction date for an installment group. Do not guess from
// competence, due date or CreatedAt when historical metadata is unavailable.
public static class ExpenseReferenceDates {
    public static DateTime? ForGroup(IEnumerable<ExpenseEntry> rows) {
        var dates=rows.Where(x=>x.OriginalReferenceDate.HasValue)
            .Select(x=>x.OriginalReferenceDate!.Value.Date).Distinct().Take(2).ToArray();
        return dates.Length==1?dates[0]:null;
    }
}
