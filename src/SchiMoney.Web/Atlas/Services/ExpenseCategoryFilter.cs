using Atlas.Domain;

namespace Atlas.Services;

// Explicit selection distinguishes an empty checklist from an unfiltered request.
// Old bookmarks with include/exclude parameters retain their original meaning.
public static class ExpenseCategoryFilter {
    public static IQueryable<ExpenseEntry> Apply(IQueryable<ExpenseEntry> query,bool explicitSelection,List<string> included,List<string> excluded) {
        if(explicitSelection && included.Count==0) return query.Where(x=>false);
        if(included.Count>0) query=query.Where(x=>included.Contains(x.Category));
        if(!explicitSelection && excluded.Count>0) query=query.Where(x=>!excluded.Contains(x.Category));
        return query;
    }
}
