using Atlas.Domain;
using Atlas.ViewModels;
using Microsoft.AspNetCore.Mvc;
using System.Security.Claims;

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
        if(!html.Contains("Desempenho operacional")||!html.Contains("Ticket médio")||!html.Contains("Renato")||html.Contains("Ir para Pessoal")||html.Contains("Ir para Business"))throw new InvalidOperationException("Dashboard markup regression.");
    }
    Console.WriteLine("Business dashboard: authenticated rendering with monthly, annual and empty data passed.");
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
}
