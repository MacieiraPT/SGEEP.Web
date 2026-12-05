using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using SGEEP.Infrastructure.Data;

namespace SGEEP.Web.Controllers
{
    [Authorize(Roles = "Aluno")]
    public class AlunoController : Controller
    {
        private readonly ApplicationDbContext _context;
        private readonly UserManager<IdentityUser> _userManager;

        public AlunoController(
            ApplicationDbContext context,
            UserManager<IdentityUser> userManager)
        {
            _context = context;
            _userManager = userManager;
        }

        public async Task<IActionResult> MeuEstagio()
        {
            var userId = _userManager.GetUserId(User);
            if (string.IsNullOrEmpty(userId)) return Forbid();

            var aluno = await _context.Alunos
                .AsNoTracking()
                .Include(a => a.Curso)
                .Include(a => a.Estagios)
                    .ThenInclude(e => e.Empresa)
                .Include(a => a.Estagios)
                    .ThenInclude(e => e.Professor)
                .Include(a => a.Estagios)
                    .ThenInclude(e => e.RegistoHoras)
                .Include(a => a.Estagios)
                    .ThenInclude(e => e.Relatorios)
                .AsSplitQuery()
                .FirstOrDefaultAsync(a => a.ApplicationUserId == userId && a.Ativo);

            if (aluno == null) return Forbid();

            return View(aluno);
        }
    }
}