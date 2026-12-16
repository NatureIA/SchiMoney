using Atlas.Data;
using Atlas.Domain;
using Atlas.Services;
using Atlas.ViewModels;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace SchiMoney.Web.Controllers;
[Authorize]
public class GoalsController(FinanceDbContext db,CurrentUser current,AuditService audit) : Controller {
    [HttpGet] public async Task<IActionResult> Index(){
        ViewBag.Goals=await db.Goals.AsNoTracking().Where(x=>x.UserId==current.Id)
            .OrderByDescending(x=>x.Id).ToListAsync();return View(new GoalInput());
    }
    [HttpPost,ValidateAntiForgeryToken] public async Task<IActionResult> Create(GoalInput input){
        if(input.TargetAmount<=0 && ModelState.IsValid)
            ModelState.AddModelError(nameof(input.TargetAmount),"Informe um valor maior que zero.");
        if(!ModelState.IsValid){
            ViewBag.Goals=await db.Goals.AsNoTracking().Where(x=>x.UserId==current.Id)
                .OrderByDescending(x=>x.Id).ToListAsync();
            return View("Index",input);
        }
        var goal=new FinancialGoal{UserId=current.Id,Name=input.Name.Trim(),TargetAmount=input.TargetAmount,
            CurrentAmount=0,Deadline=input.Deadline?.Date};db.Goals.Add(goal);
        await db.SaveChangesAsync();audit.Add("CREATE","FinancialGoal",goal.Id,new{goal.TargetAmount,goal.Deadline});
        await db.SaveChangesAsync();
        var amount=input.TargetAmount.ToString("C",System.Globalization.CultureInfo.GetCultureInfo("pt-BR"));
        TempData["Success"]=$"Meta \"{goal.Name}\" criada com valor de {amount}. Confira seus objetivos abaixo.";
        return RedirectToAction("Index");
    }
    [HttpPost,ValidateAntiForgeryToken] public async Task<IActionResult> Delete(int id){
        var goal=await db.Goals.FirstOrDefaultAsync(x=>x.Id==id&&x.UserId==current.Id);
        if(goal is null)return NotFound();db.Goals.Remove(goal);audit.Add("DELETE","FinancialGoal",id,new{goal.Name});
        await db.SaveChangesAsync();return RedirectToAction("Index");
    }
}