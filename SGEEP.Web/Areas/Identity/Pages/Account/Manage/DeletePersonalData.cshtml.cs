using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace SGEEP.Web.Areas.Identity.Pages.Account.Manage
{
    /// <summary>
    /// Desativa a auto-eliminação de contas da UI padrão do Identity para evitar
    /// registos órfãos de Alunos, Professores e Empresas. A desativação é feita
    /// exclusivamente pelo administrador ou diretor de curso.
    /// </summary>
    [Authorize]
    public class DeletePersonalDataModel : PageModel
    {
        public IActionResult OnGet()
        {
            TempData["Erro"] = "A eliminação de conta está desativada. Contacte o administrador.";
            return RedirectToAction("Index", "Home");
        }

        public IActionResult OnPost()
        {
            TempData["Erro"] = "A eliminação de conta está desativada. Contacte o administrador.";
            return RedirectToAction("Index", "Home");
        }
    }
}
