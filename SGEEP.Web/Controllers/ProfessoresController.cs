using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Rendering;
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
    [Authorize(Roles = "Administrador")]
    public class ProfessoresController : Controller
    {
        private readonly ApplicationDbContext _context;
        private readonly UserManager<IdentityUser> _userManager;
        private readonly AuditoriaService _auditoria;
        private readonly IEmailService _emailService;
        private readonly ContaIdentityService _contaIdentity;

        public ProfessoresController(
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

        // GET: Professores
        public async Task<IActionResult> Index(string? pesquisa, int? pagina)
        {
            var query = _context.Professores
                .AsNoTracking()
                .Include(p => p.Curso)
                .FiltrarContem(_context, pesquisa, p => p.Nome, p => p.Email);

            ViewBag.Pesquisa = pesquisa;
            return View(await PaginatedList<Professor>.CreateAsync(
                query.OrderBy(p => p.Nome), pagina ?? 1, 15));
        }

        // GET: Professores/Details/5
        public async Task<IActionResult> Details(int id)
        {
            var professor = await _context.Professores
                .AsNoTracking()
                .Include(p => p.Curso)
                .Include(p => p.Estagios)
                .FirstOrDefaultAsync(p => p.Id == id);

            if (professor == null) return NotFound();
            return View(professor);
        }

        // GET: Professores/Create
        public async Task<IActionResult> Create()
        {
            return View(new ProfessorViewModel
            {
                Cursos = await GetCursosSelectList()
            });
        }

        // POST: Professores/Create
        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> Create(ProfessorViewModel vm)
        {
            if (!ModelState.IsValid)
            {
                vm.Cursos = await GetCursosSelectList();
                return View(vm);
            }

            if (!await _context.Cursos.AnyAsync(c => c.Id == vm.CursoId && c.Ativo))
            {
                ModelState.AddModelError("CursoId", "A área selecionada não está ativa.");
                vm.Cursos = await GetCursosSelectList();
                return View(vm);
            }

            if (await _context.Professores.AnyAsync(p => p.Email == vm.Email))
            {
                ModelState.AddModelError("Email", "Já existe um professor com este email.");
                vm.Cursos = await GetCursosSelectList();
                return View(vm);
            }

            if (await _context.Professores.AnyAsync(p => p.NIF == vm.NIF))
            {
                ModelState.AddModelError("NIF", "Já existe um professor com este NIF.");
                vm.Cursos = await GetCursosSelectList();
                return View(vm);
            }

            if (await _userManager.FindByEmailAsync(vm.Email) != null)
            {
                ModelState.AddModelError("Email", "Já existe uma conta com este email.");
                vm.Cursos = await GetCursosSelectList();
                return View(vm);
            }

            if (vm.DiretorCurso && await _context.Professores.AnyAsync(p => p.CursoId == vm.CursoId && p.DiretorCurso && p.Ativo))
            {
                ModelState.AddModelError("DiretorCurso", "Já existe um Diretor de Curso ativo para esta área.");
                vm.Cursos = await GetCursosSelectList();
                return View(vm);
            }

            var user = new IdentityUser
            {
                UserName = vm.Email,
                Email = vm.Email,
                EmailConfirmed = true
            };

            var passwordTemporaria = PasswordGenerator.GerarTemporaria();
            var resultado = await _userManager.CreateAsync(user, passwordTemporaria);
            if (!resultado.Succeeded)
            {
                foreach (var erro in resultado.Errors)
                    ModelState.AddModelError("", erro.Description);
                vm.Cursos = await GetCursosSelectList();
                return View(vm);
            }

            await _userManager.AddToRoleAsync(user, "Professor");
            await _userManager.AddClaimAsync(user, new Claim("MustChangePassword", "true"));

            if (!vm.Ativo)
                await _contaIdentity.BloquearContaAsync(user.Id);

            var professor = new Professor
            {
                Nome = vm.Nome,
                Email = vm.Email,
                Telefone = vm.Telefone,
                NIF = vm.NIF,
                CursoId = vm.CursoId,
                DiretorCurso = vm.DiretorCurso,
                ApplicationUserId = user.Id,
                Ativo = vm.Ativo
            };

            _context.Professores.Add(professor);
            try
            {
                await _context.SaveChangesAsync();
            }
            catch (DbUpdateException)
            {
                await _contaIdentity.ApagarSeguroAsync(user);
                ModelState.AddModelError("", "Não foi possível criar o professor. Verifique se o NIF ou email já existem.");
                vm.Cursos = await GetCursosSelectList();
                return View(vm);
            }

            await _auditoria.RegistarAsync("Criar", "Professor", professor.Id, $"Professor '{professor.Nome}' criado com email {professor.Email}");

            await _emailService.EnviarAsync(vm.Email,
                "SGEEP — Conta Criada",
                EmailTemplates.Envolver(
                    EmailTemplates.Saudacao(vm.Nome) +
                    "<p>Foi criada uma conta no SGEEP para si.</p>" +
                    EmailTemplates.TabelaCredenciais(vm.Email, passwordTemporaria) +
                    EmailTemplates.CaixaAviso("Deverá alterar a password no primeiro acesso.") +
                    EmailTemplates.Assinatura()));

            TempData["Sucesso"] = $"Professor {professor.Nome} criado! Login: {vm.Email} | Password temporária: {passwordTemporaria}";
            return RedirectToAction(nameof(Index));
        }

        // GET: Professores/Edit/5
        public async Task<IActionResult> Edit(int id)
        {
            var professor = await _context.Professores.FindAsync(id);
            if (professor == null) return NotFound();

            return View(new ProfessorViewModel
            {
                Id = professor.Id,
                Nome = professor.Nome,
                Email = professor.Email,
                Telefone = professor.Telefone,
                NIF = professor.NIF,
                CursoId = professor.CursoId,
                DiretorCurso = professor.DiretorCurso,
                Ativo = professor.Ativo,
                Cursos = await GetCursosSelectList()
            });
        }

        // POST: Professores/Edit/5
        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> Edit(int id, ProfessorViewModel vm)
        {
            if (!ModelState.IsValid)
            {
                vm.Cursos = await GetCursosSelectList();
                return View(vm);
            }

            var professor = await _context.Professores.FindAsync(id);
            if (professor == null) return NotFound();

            if (await _context.Professores.AnyAsync(p => p.Email == vm.Email && p.Id != id))
            {
                ModelState.AddModelError("Email", "Já existe um professor com este email.");
                vm.Cursos = await GetCursosSelectList();
                return View(vm);
            }

            if (await _context.Professores.AnyAsync(p => p.NIF == vm.NIF && p.Id != id))
            {
                ModelState.AddModelError("NIF", "Já existe um professor com este NIF.");
                vm.Cursos = await GetCursosSelectList();
                return View(vm);
            }

            if (vm.DiretorCurso && vm.Ativo &&
                await _context.Professores.AnyAsync(p => p.CursoId == vm.CursoId && p.DiretorCurso && p.Ativo && p.Id != id))
            {
                ModelState.AddModelError("DiretorCurso", "Já existe um Diretor de Curso ativo para esta área.");
                vm.Cursos = await GetCursosSelectList();
                return View(vm);
            }

            if (!vm.Ativo && professor.Ativo &&
                await _context.Estagios.AnyAsync(e => e.ProfessorId == id && e.Estado == EstadoEstagio.Ativo))
            {
                ModelState.AddModelError("Ativo", "Não é possível desativar o professor enquanto tiver estágios ativos.");
                vm.Cursos = await GetCursosSelectList();
                return View(vm);
            }

            var editOk = await ContaIdentityService.ExecutarEmTransacaoAsync(_context, async () =>
            {
                var sync = await _contaIdentity.SincronizarAsync(professor.ApplicationUserId, vm.Email, vm.Ativo);
                if (!sync.Sucesso)
                {
                    ModelState.AddModelError(sync.ErroEmail != null ? "Email" : "", sync.ErroEmail ?? sync.ErroGeral!);
                    return false;
                }

                professor.Nome = vm.Nome;
                professor.Email = vm.Email;
                professor.Telefone = vm.Telefone;
                professor.NIF = vm.NIF;
                professor.CursoId = vm.CursoId;
                professor.DiretorCurso = vm.DiretorCurso;
                professor.Ativo = vm.Ativo;

                await _context.SaveChangesAsync();
                return true;
            });

            if (!editOk)
            {
                vm.Cursos = await GetCursosSelectList();
                return View(vm);
            }

            await _auditoria.RegistarAsync("Editar", "Professor", professor.Id, $"Professor '{professor.Nome}' editado");

            TempData["Sucesso"] = $"Professor {professor.Nome} atualizado com sucesso!";
            return RedirectToAction(nameof(Index));
        }

        // POST: Professores/Delete/5
        [HttpPost, ActionName("Delete")]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> DeleteConfirmed(int id)
        {
            var professor = await _context.Professores.FindAsync(id);
            if (professor == null) return NotFound();

            var temEstagiosAtivos = await _context.Estagios
                .AnyAsync(e => e.ProfessorId == id && e.Estado == EstadoEstagio.Ativo);

            if (temEstagiosAtivos)
            {
                TempData["Erro"] = $"Não é possível desativar o professor {professor.Nome} porque tem estágios ativos.";
                return RedirectToAction(nameof(Index));
            }

            await _contaIdentity.BloquearContaAsync(professor.ApplicationUserId);

            professor.Ativo = false;
            await _context.SaveChangesAsync();

            await _auditoria.RegistarAsync("Desativar", "Professor", professor.Id, $"Professor '{professor.Nome}' desativado");

            TempData["Sucesso"] = $"Professor {professor.Nome} desativado com sucesso!";
            return RedirectToAction(nameof(Index));
        }

        private async Task<IEnumerable<SelectListItem>> GetCursosSelectList()
        {
            return await _context.Cursos
                .AsNoTracking()
                .Where(c => c.Ativo)
                .OrderBy(c => c.Nome)
                .Select(c => new SelectListItem
                {
                    Value = c.Id.ToString(),
                    Text = c.Nome
                })
                .ToListAsync();
        }
    }
}