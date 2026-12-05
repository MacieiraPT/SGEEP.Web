using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using SGEEP.Infrastructure.Data;
using SGEEP.Web.Helpers;
using SGEEP.Web.Models.ViewModels;
using SGEEP.Web.Services;

namespace SGEEP.Web.Controllers
{
    [Authorize]
    public class AccountController : Controller
    {
        private readonly UserManager<IdentityUser> _userManager;
        private readonly SignInManager<IdentityUser> _signInManager;
        private readonly ApplicationDbContext _context;
        private readonly AuditoriaService _auditoria;
        private readonly IEmailService _emailService;

        public AccountController(
            UserManager<IdentityUser> userManager,
            SignInManager<IdentityUser> signInManager,
            ApplicationDbContext context,
            AuditoriaService auditoria,
            IEmailService emailService)
        {
            _userManager = userManager;
            _signInManager = signInManager;
            _context = context;
            _auditoria = auditoria;
            _emailService = emailService;
        }

        private bool EhApenasProfessor() =>
            User.IsInRole("Professor") && !User.IsInRole("Administrador");

        // GET: Account/ChangePassword
        public IActionResult ChangePassword()
        {
            return View(new ChangePasswordViewModel());
        }

        // POST: Account/ChangePassword
        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> ChangePassword(ChangePasswordViewModel vm)
        {
            if (!ModelState.IsValid) return View(vm);

            var user = await _userManager.GetUserAsync(User);
            if (user == null) return RedirectToPage("/Account/Login", new { area = "Identity" });

            var result = await _userManager.ChangePasswordAsync(user, vm.CurrentPassword, vm.NewPassword);
            if (!result.Succeeded)
            {
                foreach (var error in result.Errors)
                    ModelState.AddModelError("", error.Description);
                return View(vm);
            }

            var claims = await _userManager.GetClaimsAsync(user);
            var mustChangeClaim = claims.FirstOrDefault(c => c.Type == "MustChangePassword");
            if (mustChangeClaim != null)
                await _userManager.RemoveClaimAsync(user, mustChangeClaim);

            await _signInManager.RefreshSignInAsync(user);

            await _auditoria.RegistarAsync("AlterarPassword", "Utilizador", null, $"Utilizador '{user.Email}' alterou a sua password");

            TempData["Sucesso"] = "Password alterada com sucesso!";
            return RedirectToAction("Index", "Home");
        }

        // GET: Account/ResetPassword?userId=xxx
        [Authorize(Roles = "Administrador,Professor")]
        public async Task<IActionResult> ResetPassword(string? userId)
        {
            if (string.IsNullOrEmpty(userId)) return BadRequest();

            var user = await _userManager.FindByIdAsync(userId);
            if (user == null) return NotFound();

            if (EhApenasProfessor() && !await ProfessorDCPodeReporPasswordAsync(userId))
                return Forbid();

            if (await ContaEstaDesativadaAsync(user))
            {
                TempData["Erro"] = "Não é possível repor a password de uma conta desativada. Reative o utilizador primeiro.";
                return RedirecionarAposReset();
            }

            ViewBag.TargetEmail = user.Email;
            ViewBag.TargetUserId = userId;
            return View();
        }

        // POST: Account/ResetPassword
        [HttpPost, ActionName("ResetPassword")]
        [ValidateAntiForgeryToken]
        [Authorize(Roles = "Administrador,Professor")]
        public async Task<IActionResult> ResetPasswordConfirmed(string? userId)
        {
            if (string.IsNullOrEmpty(userId)) return BadRequest();

            var user = await _userManager.FindByIdAsync(userId);
            if (user == null) return NotFound();

            if (EhApenasProfessor() && !await ProfessorDCPodeReporPasswordAsync(userId))
                return Forbid();

            // Nunca desbloquear contas desativadas administrativamente (LockoutEnd = MaxValue ou Ativo = false)
            if (await ContaEstaDesativadaAsync(user))
            {
                TempData["Erro"] = "Não é possível repor a password de uma conta desativada. Reative o utilizador primeiro.";
                return RedirecionarAposReset();
            }

            var novaPassword = PasswordGenerator.GerarTemporaria();

            var token = await _userManager.GeneratePasswordResetTokenAsync(user);
            var result = await _userManager.ResetPasswordAsync(user, token, novaPassword);
            if (!result.Succeeded)
            {
                foreach (var error in result.Errors)
                    ModelState.AddModelError("", error.Description);
                ViewBag.TargetEmail = user.Email;
                ViewBag.TargetUserId = userId;
                return View();
            }

            var existingClaims = await _userManager.GetClaimsAsync(user);
            if (!existingClaims.Any(c => c.Type == "MustChangePassword"))
                await _userManager.AddClaimAsync(user, new Claim("MustChangePassword", "true"));

            // Limpar apenas bloqueio temporário por tentativas falhadas (brute-force)
            if (await _userManager.IsLockedOutAsync(user) && !ContaIdentityService.EstaDesativadaPermanentemente(user))
            {
                await _userManager.SetLockoutEndDateAsync(user, null);
                await _userManager.ResetAccessFailedCountAsync(user);
            }

            var resetPor = User.IsInRole("Administrador") ? "administrador" : "diretor de curso";
            await _auditoria.RegistarAsync("ResetPassword", "Utilizador", null,
                $"Password do utilizador '{user.Email}' foi reposta pelo {resetPor}");

            if (!string.IsNullOrEmpty(user.Email))
                await _emailService.EnviarAsync(user.Email,
                    "SGEEP — Password Reposta",
                    EmailTemplates.Envolver(
                        $"<p>A sua password no SGEEP foi reposta pelo {resetPor}.</p>" +
                        EmailTemplates.TabelaCredenciais(user.Email!, novaPassword) +
                        EmailTemplates.CaixaAviso("Deverá alterar a password no próximo acesso.") +
                        EmailTemplates.Assinatura()));

            TempData["Sucesso"] = $"Password de {user.Email} reposta! Nova password temporária: {novaPassword}";
            return RedirecionarAposReset();
        }

        // GET: Account/GerirUtilizadores
        [Authorize(Roles = "Administrador")]
        public async Task<IActionResult> GerirUtilizadores(string? pesquisa, int? pagina)
        {
            var users = _userManager.Users
                .AsNoTracking()
                .FiltrarContem(_context, pesquisa, u => u.Email, u => u.UserName)
                .OrderBy(u => u.Email);

            ViewBag.Pesquisa = pesquisa;
            return View(await SGEEP.Web.Models.PaginatedList<IdentityUser>.CreateAsync(users, pagina ?? 1, 20));
        }

        private IActionResult RedirecionarAposReset() =>
            User.IsInRole("Administrador")
                ? RedirectToAction(nameof(GerirUtilizadores))
                : RedirectToAction("Index", "Alunos");

        private async Task<bool> ContaEstaDesativadaAsync(IdentityUser user)
        {
            if (ContaIdentityService.EstaDesativadaPermanentemente(user))
                return true;

            var alunoInativo = await _context.Alunos
                .AnyAsync(a => a.ApplicationUserId == user.Id && !a.Ativo);
            if (alunoInativo) return true;

            var profInativo = await _context.Professores
                .AnyAsync(p => p.ApplicationUserId == user.Id && !p.Ativo);
            if (profInativo) return true;

            var empresaInativa = await _context.Empresas
                .AnyAsync(e => e.ApplicationUserId == user.Id && !e.Ativa);
            return empresaInativa;
        }

        private async Task<bool> ProfessorDCPodeReporPasswordAsync(string targetUserId)
        {
            var currentUserId = User.FindFirstValue(ClaimTypes.NameIdentifier);
            if (string.IsNullOrEmpty(currentUserId)) return false;

            var professor = await _context.Professores
                .AsNoTracking()
                .FirstOrDefaultAsync(p => p.ApplicationUserId == currentUserId && p.Ativo && p.DiretorCurso);

            if (professor == null) return false;

            var aluno = await _context.Alunos
                .AsNoTracking()
                .FirstOrDefaultAsync(a => a.ApplicationUserId == targetUserId);

            return aluno != null && aluno.CursoId == professor.CursoId;
        }
    }
}
