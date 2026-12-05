using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace SGEEP.Web.Areas.Identity.Pages.Account.Manage
{
    /// <summary>
    /// Redireciona para o ecrã oficial de alteração de password (que regista
    /// auditoria e limpa a claim MustChangePassword).
    /// </summary>
    [Authorize]
    public class ChangePasswordModel : PageModel
    {
        public IActionResult OnGet() => RedirectToAction("ChangePassword", "Account");
        public IActionResult OnPost() => RedirectToAction("ChangePassword", "Account");
    }
}
