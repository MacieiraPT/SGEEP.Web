using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace SGEEP.Web.Areas.Identity.Pages.Account.Manage
{
    /// <summary>
    /// Desativa a alteração direta de email na UI padrão do Identity para manter
    /// a conta sincronizada com as entidades de domínio (Aluno/Professor/Empresa).
    /// </summary>
    [Authorize]
    public class EmailModel : PageModel
    {
        public IActionResult OnGet()
        {
            TempData["Erro"] = "Para alterar o seu email, contacte o administrador.";
            return RedirectToAction("Index", "Home");
        }

        public IActionResult OnPost()
        {
            TempData["Erro"] = "Para alterar o seu email, contacte o administrador.";
            return RedirectToAction("Index", "Home");
        }

        public IActionResult OnPostChangeEmail() => OnPost();
        public IActionResult OnPostSendVerificationEmail() => OnPost();
    }
}
