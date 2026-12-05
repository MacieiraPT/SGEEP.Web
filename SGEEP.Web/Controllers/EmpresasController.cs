using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using SGEEP.Core.Entities;
using SGEEP.Core.Enums;
using SGEEP.Infrastructure.Data;
using SGEEP.Web.Helpers;
using SGEEP.Web.Models;
using SGEEP.Web.Models.ViewModels;
using SGEEP.Web.Services;

namespace SGEEP.Web.Controllers
{
    [Authorize(Roles = "Administrador,Professor")]
    public class EmpresasController : Controller
    {
        private readonly ApplicationDbContext _context;
        private readonly UserManager<IdentityUser> _userManager;
        private readonly AuditoriaService _auditoria;
        private readonly IEmailService _emailService;
        private readonly ContaIdentityService _contaIdentity;

        public EmpresasController(
            ApplicationDbContext context,
            UserManager<IdentityUser> userManager,
            AuditoriaService auditoria,
            IEmailService emailService,
            ContaIdentityService contaIdentity)
        {
            _context = context;
            _userManager = userManager;
            _auditoria = auditoria;
            _emailService = emailService;
            _contaIdentity = contaIdentity;
        }

        // GET: Empresas
        public async Task<IActionResult> Index(string? pesquisa, int? pagina)
        {
            var query = _context.Empresas
                .AsNoTracking()
                .FiltrarContem(_context, pesquisa, e => e.Nome, e => e.NIF, e => e.Cidade);

            ViewBag.Pesquisa = pesquisa;
            return View(await PaginatedList<Empresa>.CreateAsync(
                query.OrderBy(e => e.Nome), pagina ?? 1, 15));
        }

        // GET: Empresas/Details/5
        public async Task<IActionResult> Details(int id)
        {
            var empresa = await _context.Empresas
                .AsNoTracking()
                .Include(e => e.Estagios)
                .FirstOrDefaultAsync(e => e.Id == id);

            if (empresa == null) return NotFound();
            return View(empresa);
        }

        // GET: Empresas/Create
        [Authorize(Roles = "Administrador")]
        public IActionResult Create()
        {
            return View(new EmpresaViewModel());
        }

        // POST: Empresas/Create
        [HttpPost]
        [ValidateAntiForgeryToken]
        [Authorize(Roles = "Administrador")]
        public async Task<IActionResult> Create(EmpresaViewModel vm)
        {
            if (!ModelState.IsValid) return View(vm);

            if (await _context.Empresas.AnyAsync(e => e.NIF == vm.NIF))
            {
                ModelState.AddModelError("NIF", "Já existe uma empresa com este NIF.");
                return View(vm);
            }

            if (await _userManager.FindByEmailAsync(vm.EmailTutor) != null)
            {
                ModelState.AddModelError("EmailTutor", "Já existe uma conta com este email.");
                return View(vm);
            }

            var user = new IdentityUser
            {
                UserName = vm.EmailTutor,
                Email = vm.EmailTutor,
                EmailConfirmed = true
            };

            var passwordTemporaria = PasswordGenerator.GerarTemporaria();
            var resultado = await _userManager.CreateAsync(user, passwordTemporaria);
            if (!resultado.Succeeded)
            {
                foreach (var erro in resultado.Errors)
                    ModelState.AddModelError("", erro.Description);
                return View(vm);
            }

            await _userManager.AddToRoleAsync(user, "Empresa");
            await _userManager.AddClaimAsync(user, new Claim("MustChangePassword", "true"));

            if (!vm.Ativa)
                await _contaIdentity.BloquearContaAsync(user.Id);

            var empresa = new Empresa
            {
                Nome = vm.Nome,
                NIF = vm.NIF,
                Morada = vm.Morada,
                Cidade = vm.Cidade,
                Setor = vm.Setor,
                NomeTutor = vm.NomeTutor,
                EmailTutor = vm.EmailTutor,
                TelefoneTutor = vm.TelefoneTutor,
                Ativa = vm.Ativa,
                ApplicationUserId = user.Id
            };

            _context.Empresas.Add(empresa);
            try
            {
                await _context.SaveChangesAsync();
            }
            catch (DbUpdateException)
            {
                await _contaIdentity.ApagarSeguroAsync(user);
                ModelState.AddModelError("", "Não foi possível criar a empresa. Verifique se o NIF ou email já existem.");
                return View(vm);
            }

            await _auditoria.RegistarAsync("Criar", "Empresa", empresa.Id, $"Empresa '{empresa.Nome}' criada");

            // Enviar email com credenciais de acesso ao tutor
            await _emailService.EnviarAsync(vm.EmailTutor,
                "SGEEP — Conta Criada",
                EmailTemplates.Envolver(
                    EmailTemplates.Saudacao(vm.NomeTutor) +
                    $"<p>Foi criada uma conta no SGEEP para a empresa <strong>{EmailTemplates.Texto(vm.Nome)}</strong>.</p>" +
                    EmailTemplates.TabelaCredenciais(vm.EmailTutor, passwordTemporaria) +
                    EmailTemplates.CaixaAviso("Deverá alterar a password no primeiro acesso.") +
                    EmailTemplates.Assinatura()));

            TempData["Sucesso"] = $"Empresa {empresa.Nome} criada! Login Tutor: {vm.EmailTutor} | Password temporária: {passwordTemporaria}";
            return RedirectToAction(nameof(Index));
        }

        // GET: Empresas/Edit/5
        [Authorize(Roles = "Administrador")]
        public async Task<IActionResult> Edit(int id)
        {
            var empresa = await _context.Empresas.FindAsync(id);
            if (empresa == null) return NotFound();

            return View(new EmpresaViewModel
            {
                Id = empresa.Id,
                Nome = empresa.Nome,
                NIF = empresa.NIF,
                Morada = empresa.Morada,
                Cidade = empresa.Cidade,
                Setor = empresa.Setor,
                NomeTutor = empresa.NomeTutor,
                EmailTutor = empresa.EmailTutor,
                TelefoneTutor = empresa.TelefoneTutor,
                Ativa = empresa.Ativa
            });
        }

        // POST: Empresas/Edit/5
        [HttpPost]
        [ValidateAntiForgeryToken]
        [Authorize(Roles = "Administrador")]
        public async Task<IActionResult> Edit(int id, EmpresaViewModel vm)
        {
            if (!ModelState.IsValid) return View(vm);

            var empresa = await _context.Empresas.FindAsync(id);
            if (empresa == null) return NotFound();

            if (await _context.Empresas.AnyAsync(e => e.NIF == vm.NIF && e.Id != id))
            {
                ModelState.AddModelError("NIF", "Já existe uma empresa com este NIF.");
                return View(vm);
            }

            if (!vm.Ativa && empresa.Ativa &&
                await _context.Estagios.AnyAsync(e => e.EmpresaId == id && e.Estado == EstadoEstagio.Ativo))
            {
                ModelState.AddModelError("Ativa", "Não é possível desativar a empresa enquanto tiver estágios ativos.");
                return View(vm);
            }

            var editOk = await ContaIdentityService.ExecutarEmTransacaoAsync(_context, async () =>
            {
                var sync = await _contaIdentity.SincronizarAsync(empresa.ApplicationUserId, vm.EmailTutor, vm.Ativa);
                if (!sync.Sucesso)
                {
                    ModelState.AddModelError(sync.ErroEmail != null ? "EmailTutor" : "", sync.ErroEmail ?? sync.ErroGeral!);
                    return false;
                }

                empresa.Nome = vm.Nome;
                empresa.NIF = vm.NIF;
                empresa.Morada = vm.Morada;
                empresa.Cidade = vm.Cidade;
                empresa.Setor = vm.Setor;
                empresa.NomeTutor = vm.NomeTutor;
                empresa.EmailTutor = vm.EmailTutor;
                empresa.TelefoneTutor = vm.TelefoneTutor;
                empresa.Ativa = vm.Ativa;

                await _context.SaveChangesAsync();
                return true;
            });

            if (!editOk) return View(vm);

            await _auditoria.RegistarAsync("Editar", "Empresa", empresa.Id, $"Empresa '{empresa.Nome}' editada");

            TempData["Sucesso"] = $"Empresa {empresa.Nome} atualizada com sucesso!";
            return RedirectToAction(nameof(Index));
        }

        // POST: Empresas/Delete/5
        [HttpPost, ActionName("Delete")]
        [ValidateAntiForgeryToken]
        [Authorize(Roles = "Administrador")]
        public async Task<IActionResult> DeleteConfirmed(int id)
        {
            var empresa = await _context.Empresas.FindAsync(id);
            if (empresa == null) return NotFound();

            var temEstagiosAtivos = await _context.Estagios
                .AnyAsync(e => e.EmpresaId == id && e.Estado == EstadoEstagio.Ativo);

            if (temEstagiosAtivos)
            {
                TempData["Erro"] = $"Não é possível desativar a empresa {empresa.Nome} porque tem estágios ativos.";
                return RedirectToAction(nameof(Index));
            }

            await _contaIdentity.BloquearContaAsync(empresa.ApplicationUserId);

            empresa.Ativa = false;
            await _context.SaveChangesAsync();

            await _auditoria.RegistarAsync("Desativar", "Empresa", empresa.Id, $"Empresa '{empresa.Nome}' desativada");

            TempData["Sucesso"] = $"Empresa {empresa.Nome} desativada com sucesso!";
            return RedirectToAction(nameof(Index));
        }
    }
}
