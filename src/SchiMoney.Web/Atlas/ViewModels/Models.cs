using System.ComponentModel.DataAnnotations;
using Microsoft.AspNetCore.Mvc;
using Atlas.Domain;

namespace Atlas.ViewModels;
public class LoginInput {
    [Required,MaxLength(180)] public string Email {get;set;}="";
    [Required] public string Password {get;set;}="";
    public string? ReturnUrl {get;set;}
}
public class SetupInput : LoginInput {
    [Required,MaxLength(120)] public string Name {get;set;}="";
    [Required] public string SetupKey {get;set;}="";
}
public class RevenueInput {
    public long? Id {get;set;}
    [Required,MaxLength(160)] public string ItemName {get;set;}="";
    [MaxLength(160)] public string? NewItemName {get;set;}
    [ModelBinder(BinderType=typeof(MoneyAmountModelBinder))]
    [Range(typeof(decimal),"0.01","999999999999.99",ParseLimitsInInvariantCulture=true,ConvertValueInInvariantCulture=true,ErrorMessage="Informe um valor maior que zero, com até duas casas decimais.")] public decimal Amount {get;set;}
    [Required] public string PaymentMethod {get;set;}="Pix";
    [MaxLength(160)] public string? ReferenceName {get;set;}
    public bool Received {get;set;}=true;
    [Required,DataType(DataType.Date)] public DateTime? ReferenceDate {get;set;}
    public bool ConfirmHistoricalRecurrence {get;set;}
    [DataType(DataType.Date)] public DateTime? ExpectedReceiptDate {get;set;}
    [DataType(DataType.Date)] public DateTime? ReceivedDate {get;set;}
    [MaxLength(1000)] public string? Notes {get;set;}
    public bool IsRecurring {get;set;}
    public List<RevenueItem> Items {get;set;}=[];
    public bool ExistingRecurring {get;set;}
}
public class ExpenseInput {
    public long? Id {get;set;}
    [Required,MaxLength(250)] public string Description {get;set;}="";
    [Required,MaxLength(100)] public string Category {get;set;}="Outros";
    [MaxLength(100)] public string? NewCategory {get;set;}
    [Required] public string ExpenseType {get;set;}="Variável";
    [ModelBinder(BinderType=typeof(MoneyAmountModelBinder))]
    [Range(typeof(decimal),"0.01","999999999999.99",ParseLimitsInInvariantCulture=true,ConvertValueInInvariantCulture=true,ErrorMessage="Informe um valor maior que zero, com até duas casas decimais.")] public decimal Amount {get;set;}
    [Required] public string PaymentMethod {get;set;}="Pix";
    public bool Paid {get;set;}
    public bool IsRecurring {get;set;}
    public bool IsPreviousMonth {get;set;}
    [Required,DataType(DataType.Date)] public DateTime? ReferenceDate {get;set;}
    public bool ConfirmHistoricalRecurrence {get;set;}
    [Range(1,120)] public int Installments {get;set;}=1;
    [DataType(DataType.Date)] public DateTime? FirstBillDate {get;set;}
    [DataType(DataType.Date)] public DateTime? DueDate {get;set;}
    [MaxLength(1000)] public string? Notes {get;set;}
    public List<string> Categories {get;set;}=[];
    public bool ExistingRecurring {get;set;}
}
public class InstallmentGroupInput {
    public Guid GroupId {get;set;}
    [Required,MaxLength(250)] public string Description {get;set;}="";
    [Required,MaxLength(100)] public string Category {get;set;}="Outros";
    [MaxLength(100)] public string? NewCategory {get;set;}
    [Required] public string ExpenseType {get;set;}="Variável";
    [ModelBinder(BinderType=typeof(MoneyAmountModelBinder))]
    [Range(typeof(decimal),"0.01","999999999999.99",ParseLimitsInInvariantCulture=true,ConvertValueInInvariantCulture=true,ErrorMessage="Informe um valor maior que zero, com até duas casas decimais.")] public decimal Amount {get;set;}
    [Required] public string PaymentMethod {get;set;}="Crédito";
    [Range(1,120)] public int Installments {get;set;}=1;
    [Required,DataType(DataType.Date)] public DateTime FirstInstallmentDate {get;set;}
    [DataType(DataType.Date)] public DateTime? ReferenceDate {get;set;}
    [DataType(DataType.Date)] public DateTime? FirstDueDate {get;set;}
    [MaxLength(1000)] public string? Notes {get;set;}
    public List<string> Categories {get;set;}=[];
    public int CurrentInstallments {get;set;}
    public int PaidCount {get;set;}
    public int LastPaidNumber {get;set;}
    public decimal PaidAmountTotal {get;set;}
}
public class ItemInput {
    public int? Id {get;set;}
    [Required,MaxLength(160)] public string Name {get;set;}="";
    public decimal Price {get;set;}
    public bool Active {get;set;}=true;
}
public class GoalInput {
    [Required,MaxLength(160)] public string Name {get;set;}="";
    [ModelBinder(BinderType=typeof(MoneyAmountModelBinder))]
    [Range(typeof(decimal),"0.01","999999999999.99",ParseLimitsInInvariantCulture=true,ConvertValueInInvariantCulture=true,ErrorMessage="Informe um valor maior que zero, com até duas casas decimais.")] public decimal TargetAmount {get;set;}
    [DataType(DataType.Date)] public DateTime? Deadline {get;set;}
}
public record ReceiptBucketVm(string Key,string Label,int Count,decimal Amount);
public class RevenueListVm {
    public int Page {get;set;}=1;
    public int PageSize {get;set;}=100;
    public int TotalRows {get;set;}
    public int TotalPages => Math.Max(1,(int)Math.Ceiling(TotalRows/(double)PageSize));
    public DateTime Today {get;set;}
    public string? Status {get;set;}
    public string? Group {get;set;}
    public List<ReceiptBucketVm> Buckets {get;set;}=[];
    public List<RevenueEntry> Rows {get;set;}=[];
    public string? Search {get;set;}
    public string? PaymentMethod {get;set;}
    public int? Year {get;set;}
    public int? Month {get;set;}
}
public record DueBucketVm(string Key,string Label,int Count,decimal Amount);
public class ExpenseListVm {
    public string? DueGroup {get;set;}
    public List<DueBucketVm> DueBuckets {get;set;}=[];
    public List<ExpenseEntry> Rows {get;set;}=[];
    public string? Search {get;set;}
    public string? Status {get;set;}
    public string? Category {get;set;}
    public string? ExpenseType {get;set;}
    public string? PaymentMethod {get;set;}
    public int? Year {get;set;}
    public int? Month {get;set;}
    public List<string> Categories {get;set;}=[];
    public HashSet<Guid> ActiveSeries {get;set;}=[];
    public List<string> SelectedStatuses {get;set;}=[];
    public List<string> IncludedCategories {get;set;}=[];
    public List<string> ExcludedCategories {get;set;}=[];
    public List<string> SelectedCategories {get;set;}=[];
    public bool CategoryFilterActive {get;set;}
    public List<string> SelectedExpenseTypes {get;set;}=[];
    public List<string> SelectedPaymentMethods {get;set;}=[];
    public int FilteredCount {get;set;}
    public decimal FilteredTotal {get;set;}
    public decimal FilteredPaidTotal {get;set;}
    public decimal FilteredPendingTotal {get;set;}
}
public record NamedAmount(string Name,decimal Amount);
public record MonthlyPoint(int Year,int Month,string Label,decimal Income,decimal Expense,decimal Result,decimal Received=0m);
public record FinanceActivityVm(long Id,bool IsRevenue,string Name,DateTime Date,decimal Amount,string Status);
public record CashflowDayVm(int Day,decimal Incoming,decimal Outgoing,decimal Net);
public record ForecastEntryVm(long Id,bool IsRevenue,string Name,DateTime ExpectedDate,decimal Amount);
public record MonthlyForecastVm(int Index,int Year,int Month,string Label,decimal Incoming,decimal Outgoing,List<ForecastEntryVm> Entries) {
    public decimal Result => Incoming-Outgoing;
}
public record FinancialAlertVm(string Key,string Label,int Count,decimal Amount,string Url);
public class DashboardVm {
    public bool FullYear {get;set;}
    public string PeriodLabel {get;set;}="";
    public DateTime Today {get;set;}
    public List<FinancialAlertVm> Alerts {get;set;}=[];
    public List<CashflowDayVm> CashflowDays {get;set;}=[];
    public List<MonthlyForecastVm> MonthlyForecast {get;set;}=[];
    // Annual registered revenue/expense totals, regardless of the selected month.
    public List<MonthlyPoint> AnnualHistory {get;set;}=[];
    public Dictionary<int,List<NamedAmount>> AnnualCategories {get;set;}=new();
    public List<FinanceActivityVm> Activity {get;set;}=[];
    public int ForecastDays {get;set;}=30;
    public decimal ReceivedInPeriod {get;set;}
    public decimal ExpensesPaidInPeriod {get;set;}
    public int Year {get;set;}
    public int Month {get;set;}
    public decimal Revenue {get;set;}
    public decimal Expenses {get;set;}
    public decimal Profit => Revenue-Expenses;
    public decimal AccumulatedResult {get;set;}
    public decimal Margin => Revenue<=0?0:Math.Round(Profit/Revenue*100,1);
    public int SalesCount {get;set;}
    public decimal Ticket => SalesCount==0?0:Revenue/SalesCount;
    public decimal ProjectedRevenue {get;set;}
    public decimal ReceivedRevenue {get;set;}
    public decimal PendingRevenue {get;set;}
    public decimal ExpectedReceipts30Days {get;set;}
    public decimal DueExpenses30Days {get;set;}
    public decimal ExpectedCashflow30Days => ExpectedReceipts30Days-DueExpenses30Days;
    public decimal OverdueReceipts {get;set;}
    public int OverdueReceiptsCount {get;set;}
    public decimal Target {get;set;}
    public decimal Remaining => Math.Max(0,Target-Revenue);
    public decimal DailyNeeded {get;set;}
    public string Insight {get;set;}="";
    public List<NamedAmount> Categories {get;set;}=[];
    public List<NamedAmount> Sources {get;set;}=[];
    public List<MonthlyPoint> History {get;set;}=[];
    public List<RevenueEntry> Recent {get;set;}=[];
}
public class ReportVm {
    public int Year {get;set;}
    public decimal Revenue {get;set;}
    // Total annual commitments, including both paid and pending entries.
    public decimal Expenses {get;set;}
    public decimal PaidExpenses {get;set;}
    public decimal ReceivedRevenue {get;set;}
    public decimal PendingRevenue {get;set;}
    public decimal PendingExpenses {get;set;}
    public decimal Profit => Revenue-Expenses;
    public decimal Margin => Revenue<=0?0:Math.Round(Profit/Revenue*100,1);
    public int SourceCount {get;set;}
    public List<MonthlyPoint> Months {get;set;}=[];
    public List<NamedAmount> Sources {get;set;}=[];
    public List<NamedAmount> Categories {get;set;}=[];
    public List<NamedAmount> Methods {get;set;}=[];
}