using Atlas.Domain;
using Atlas.ViewModels;
using Microsoft.AspNetCore.Mvc;
using System.Security.Claims;
using System.Globalization;
using System.ComponentModel.DataAnnotations;
using System.Net.Http.Json;

CultureInfo.DefaultThreadCurrentCulture=CultureInfo.GetCultureInfo("pt-BR");
CultureInfo.DefaultThreadCurrentUICulture=CultureInfo.GetCultureInfo("pt-BR");
CultureInfo.CurrentCulture=CultureInfo.GetCultureInfo("pt-BR");
CultureInfo.CurrentUICulture=CultureInfo.GetCultureInfo("pt-BR");

var builder=WebApplication.CreateBuilder(new WebApplicationOptions {
    ApplicationName=typeof(DashboardVm).Assembly.GetName().Name,
    EnvironmentName="Development"
});
builder.WebHost.UseUrls("http://127.0.0.1:0");
builder.Services.AddControllersWithViews().AddApplicationPart(typeof(DashboardVm).Assembly).AddApplicationPart(typeof(RenderProbeController).Assembly);
var app=builder.Build();
app.UseDeveloperExceptionPage();
app.UseRouting();
app.Use(async (context,next)=>{
    context.User=new ClaimsPrincipal(new ClaimsIdentity(new[]{
        new Claim(ClaimTypes.NameIdentifier,"synthetic-render-probe"),
        new Claim(ClaimTypes.Name,"render-probe@example.invalid"),
        new Claim("atlas_display_name","Renato"),
        new Claim("atlas_business_enabled","true")
    },"RenderProbe"));
    await next();
});
app.MapControllerRoute("default","{controller=Home}/{action=Index}/{id?}");
await app.StartAsync();
try {
    using var client=new HttpClient{BaseAddress=new Uri(app.Urls.Single())};
    foreach(var query in new[]{"?year=2026&month=12","?year=2026&month=0","?year=2026&month=12&empty=true"}) {
        using var response=await client.GetAsync("/RenderProbe/Index"+query);
        var html=await response.Content.ReadAsStringAsync();
        if(!response.IsSuccessStatusCode)throw new InvalidOperationException("Dashboard render failed: "+(int)response.StatusCode+" "+html);
        if(!html.Contains("Desempenho operacional")||!html.Contains("Ticket médio")||!html.Contains("Renato")||html.Contains("Ir para Pessoal")||html.Contains("Ir para Business")||html.Contains("href=\"/Goals\"")||html.Contains("Meta de faturamento"))throw new InvalidOperationException("Dashboard markup regression.");
    }
    Console.WriteLine("Business dashboard: authenticated rendering with monthly, annual and empty data passed.");
    foreach(var path in new[]{"Expense","Expense?edit=true","Revenue","Revenue?edit=true","Installments","Profile"}) {
        using var response=await client.GetAsync("/RenderProbe/"+path);
        var html=await response.Content.ReadAsStringAsync();
        if(!response.IsSuccessStatusCode)throw new InvalidOperationException("Form render failed: "+path+" "+(int)response.StatusCode+" "+html);
        if(path=="Profile"&&(html.Contains("Importar dados financeiros")||html.Contains("id=\"atlasMigrationForm\"")||html.Contains("Salvar nome")||html.Contains("name=\"displayName\"")))throw new InvalidOperationException("Business must not render migration or name editing forms.");
        if(path.StartsWith("Expense")&&!html.Contains("expenseForm"))throw new InvalidOperationException("Expense form missing.");
        if(path.StartsWith("Revenue")&&!html.Contains("revenueForm"))throw new InvalidOperationException("Revenue form missing.");
    }
    foreach(var path in new[]{"ValidateExpense","ValidateRevenue"}) {
        var fields=new Dictionary<string,string>{
            ["Description"]="Despesa",["Category"]="Outros",["ExpenseType"]="Variável",["ItemName"]="Serviço",
            ["PaymentMethod"]="Pix",["ReferenceDate"]="2026-12-16",["Amount"]="1.250,50",["Installments"]="1"
        };
        using var valid=await client.PostAsync("/RenderProbe/"+path,new FormUrlEncodedContent(fields));
        var json=await valid.Content.ReadFromJsonAsync<ProbeValidation>();
        if(!valid.IsSuccessStatusCode||json is null||!json.Valid||json.Amount!=1250.50m)throw new InvalidOperationException("pt-BR money binding failed: "+path);
        fields["Amount"]="0,00";
        using var invalid=await client.PostAsync("/RenderProbe/"+path,new FormUrlEncodedContent(fields));
        var invalidJson=await invalid.Content.ReadFromJsonAsync<ProbeValidation>();
        if(!invalid.IsSuccessStatusCode||invalidJson is null||invalidJson.Valid)throw new InvalidOperationException("Zero amount accepted: "+path);
    }
    foreach(var type in new[]{typeof(ExpenseInput),typeof(RevenueInput),typeof(InstallmentGroupInput),typeof(GoalInput)}) {
        var property=type.GetProperty(type==typeof(GoalInput)?"TargetAmount":"Amount")!;
        var range=(RangeAttribute)Attribute.GetCustomAttribute(property,typeof(RangeAttribute))!;
        if(!range.IsValid(0.01m)||!range.IsValid(999999999999.99m)||range.IsValid(0m)||range.IsValid(1000000000000m))throw new InvalidOperationException("Incorrect money bounds: "+type.Name);
    }
    Console.WriteLine("pt-BR financial forms, model binding, amount limits and Business profile passed.");
} finally { await app.StopAsync(); }

public sealed class RenderProbeController:Controller {
    public IActionResult Index(int year=2026,int month=12,bool empty=false) {
        var model=new DashboardVm {
            Year=year,Month=month,FullYear=month==0,Today=new DateTime(2026,12,16),PeriodLabel="Dezembro 2026",
            Revenue=empty?0:200m,Expenses=empty?0:1500m,SalesCount=empty?0:2,Target=empty?0:1000m,ProjectedRevenue=400m,
            AnnualHistory=Enumerable.Range(1,12).Select(m=>new MonthlyPoint(year,m,m.ToString(),empty?0:200m,empty?0:1500m,empty?0:-1300m)).ToList(),
            Sources=empty?[]:[new NamedAmount("Serviço",200m)],
            Recent=empty?[]:[new RevenueEntry{Id=1,RevenueItemName="Serviço",Date=new DateTime(2026,12,16),PaymentMethod="Pix",Amount=200m,ReferenceName="Cliente"}]
        };
        model.History=model.AnnualHistory;
        return View("~/Views/Home/Index.cshtml",model);
    }
    public IActionResult Expense(bool edit=false)=>View("~/Views/Expenses/Form.cshtml",new ExpenseInput{Id=edit?1L:null,ReferenceDate=new DateTime(2026,12,16),Amount=edit?1250.50m:0m,Categories=["Outros","Serviços"],Description=edit?"Despesa":""});
    public IActionResult Revenue(bool edit=false)=>View("~/Views/Revenue/Form.cshtml",new RevenueInput{Id=edit?1L:null,ReferenceDate=new DateTime(2026,12,16),Amount=edit?1250.50m:0m,ItemName=edit?"Serviço":"",Items=[new RevenueItem{Name="Serviço",Active=true,Price=0.01m}]});
    public IActionResult Installments()=>View("~/Views/Expenses/Installments.cshtml",new InstallmentGroupInput{GroupId=Guid.NewGuid(),FirstInstallmentDate=new DateTime(2026,12,16),Amount=1250.50m,Categories=["Outros"]});
    public IActionResult Goals(){ViewBag.Goals=new List<FinancialGoal>();return View("~/Views/Goals/Index.cshtml",new GoalInput());}
    public IActionResult Profile()=>View("~/Views/Account/Index.cshtml",new AccountProfileVm("Renato","render-probe@example.invalid",null,false));
    [HttpPost] public IActionResult ValidateExpense(ExpenseInput input)=>Json(new ProbeValidation(ModelState.IsValid,input.Amount));
    [HttpPost] public IActionResult ValidateRevenue(RevenueInput input)=>Json(new ProbeValidation(ModelState.IsValid,input.Amount));
}
public sealed record ProbeValidation(bool Valid,decimal Amount);
