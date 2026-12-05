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
    [Authorize(Roles = "Administrador,Professor")]
    public class AlunosController : Controller
    {
        private readonly ApplicationDbContext _context;
        private readonly UserManager<IdentityUser> _userManager;
        private readonly AuditoriaService _auditoria;
        private readonly IEmailService _emailService;
        private readonly ContaIdentityService _contaIdentity;

        public AlunosController(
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

        private bool EhApenasProfessor() =>
            User.IsInRole("Professor") && !User.IsInRole("Administrador");

        // GET: Alunos
        public async Task<IActionResult> Index(string? pesquisa, int? cursoId, int? pagina)
        {
            var query = _context.Alunos
                .AsNoTracking()
                .Include(a => a.Curso)
                .AsQueryable();

            if (EhApenasProfessor())
            {
                var professor = await ObterProfessorAtualAsync();
                if (professor == null) return Forbid();

                query = query.Where(a => a.CursoId == professor.CursoId);
                ViewBag.CursoFixo = true;
                ViewBag.EhDiretorCurso = professor.DiretorCurso;
            }

            query = query.FiltrarContem(_context, pesquisa, a => a.Nome, a => a.NumeroAluno, a => a.Email);

            if (cursoId.HasValue && !EhApenasProfessor())
                query = query.Where(a => a.CursoId == cursoId);

            ViewBag.Pesquisa = pesquisa;
            ViewBag.CursoId = cursoId;
            ViewBag.Cursos = new SelectList(
                await _context.Cursos.AsNoTracking().Where(c => c.Ativo).OrderBy(c => c.Nome).ToListAsync(), "Id", "Nome");

            return View(await PaginatedList<Aluno>.CreateAsync(
                query.OrderBy(a => a.Nome), pagina ?? 1, 15));
        }

        // GET: Alunos/Details/5
        public async Task<IActionResult> Details(int id)
        {
            var aluno = await _context.Alunos
                .AsNoTracking()
                .Include(a => a.Curso)
                .Include(a => a.Estagios)
                .FirstOrDefaultAsync(a => a.Id == id);

            if (aluno == null) return NotFound();

            if (EhApenasProfessor())
            {
                var professor = await ObterProfessorAtualAsync();
                if (professor == null || aluno.CursoId != professor.CursoId)
                    return Forbid();

                ViewBag.EhDiretorCurso = professor.DiretorCurso;
            }

            return View(aluno);
        }

        // GET: Alunos/Create
        public async Task<IActionResult> Create()
        {
            var vm = new AlunoViewModel();

            if (EhApenasProfessor())
            {
                var professor = await ObterProfessorAtualAsync();
                if (professor == null) return Forbid();
                if (!professor.DiretorCurso)
                {
                    TempData["Erro"] = "Apenas Diretores de Curso podem adicionar alunos.";
                    return RedirectToAction(nameof(Index));
                }
                vm.CursoId = professor.CursoId;
                ViewBag.CursoFixo = true;
            }

            vm.Cursos = await GetCursosSelectList();
            return View(vm);
        }

        // POST: Alunos/Create
        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> Create(AlunoViewModel vm)
        {
            if (EhApenasProfessor())
            {
                var professor = await ObterProfessorAtualAsync();
                if (professor == null) return Forbid();
                if (!professor.DiretorCurso)
                {
                    TempData["Erro"] = "Apenas Diretores de Curso podem adicionar alunos.";
                    return RedirectToAction(nameof(Index));
                }
                vm.CursoId = professor.CursoId;
                ModelState.Remove(nameof(vm.CursoId));
                ViewBag.CursoFixo = true;
            }

            if (!ModelState.IsValid)
            {
                vm.Cursos = await GetCursosSelectList();
                return View(vm);
            }

            if (!await _context.Cursos.AnyAsync(c => c.Id == vm.CursoId && c.Ativo))
            {
                ModelState.AddModelError("CursoId", "O curso selecionado não está ativo.");
                vm.Cursos = await GetCursosSelectList();
                return View(vm);
            }

            if (await _context.Alunos.AnyAsync(a => a.NumeroAluno == vm.NumeroAluno))
            {
                ModelState.AddModelError("NumeroAluno", "Já existe um aluno com este número.");
                vm.Cursos = await GetCursosSelectList();
                return View(vm);
            }

            if (await _context.Alunos.AnyAsync(a => a.NIF == vm.NIF))
            {
                ModelState.AddModelError("NIF", "Já existe um aluno com este NIF.");
                vm.Cursos = await GetCursosSelectList();
                return View(vm);
            }

            if (await _userManager.FindByEmailAsync(vm.Email) != null)
            {
                ModelState.AddModelError("Email", "Já existe uma conta com este email.");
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

            await _userManager.AddToRoleAsync(user, "Aluno");
            await _userManager.AddClaimAsync(user, new Claim("MustChangePassword", "true"));

            if (!vm.Ativo)
                await _contaIdentity.BloquearContaAsync(user.Id);

            var aluno = new Aluno
            {
                Nome = vm.Nome,
                Email = vm.Email,
                Telefone = vm.Telefone,
                NIF = vm.NIF,
                NumeroAluno = vm.NumeroAluno,
                Turma = vm.Turma,
                CursoId = vm.CursoId,
                ApplicationUserId = user.Id,
                Ativo = vm.Ativo
            };

            _context.Alunos.Add(aluno);
            try
            {
                await _context.SaveChangesAsync();
            }
            catch (DbUpdateException)
            {
                await _contaIdentity.ApagarSeguroAsync(user);
                ModelState.AddModelError("", "Não foi possível criar o aluno. Verifique se o NIF, número ou email já existem.");
                vm.Cursos = await GetCursosSelectList();
                return View(vm);
            }

            await _auditoria.RegistarAsync("Criar", "Aluno", aluno.Id, $"Aluno '{aluno.Nome}' criado com email {aluno.Email}");

            await _emailService.EnviarAsync(vm.Email,
                "SGEEP — Conta Criada",
                EmailTemplates.Envolver(
                    EmailTemplates.Saudacao(vm.Nome) +
                    "<p>Foi criada uma conta no SGEEP para si.</p>" +
                    EmailTemplates.TabelaCredenciais(vm.Email, passwordTemporaria) +
                    EmailTemplates.CaixaAviso("Deverá alterar a password no primeiro acesso.") +
                    EmailTemplates.Assinatura()));

            TempData["Sucesso"] = $"Aluno {aluno.Nome} criado! Login: {vm.Email} | Password temporária: {passwordTemporaria}";
            return RedirectToAction(nameof(Index));
        }

        // GET: Alunos/Edit/5
        public async Task<IActionResult> Edit(int id)
        {
            var aluno = await _context.Alunos.FindAsync(id);
            if (aluno == null) return NotFound();

            if (EhApenasProfessor())
            {
                var professor = await ObterProfessorAtualAsync();
                if (professor == null || aluno.CursoId != professor.CursoId) return Forbid();
                if (!professor.DiretorCurso)
                {
                    TempData["Erro"] = "Apenas Diretores de Curso podem editar alunos.";
                    return RedirectToAction(nameof(Index));
                }
                ViewBag.CursoFixo = true;
            }

            return View(new AlunoViewModel
            {
                Id = aluno.Id,
                Nome = aluno.Nome,
                Email = aluno.Email,
                Telefone = aluno.Telefone,
                NIF = aluno.NIF,
                NumeroAluno = aluno.NumeroAluno,
                Turma = aluno.Turma,
                CursoId = aluno.CursoId,
                Ativo = aluno.Ativo,
                Cursos = await GetCursosSelectList()
            });
        }

        // POST: Alunos/Edit/5
        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> Edit(int id, AlunoViewModel vm)
        {
            var aluno = await _context.Alunos.FindAsync(id);
            if (aluno == null) return NotFound();

            if (EhApenasProfessor())
            {
                var professor = await ObterProfessorAtualAsync();
                if (professor == null || aluno.CursoId != professor.CursoId) return Forbid();
                if (!professor.DiretorCurso)
                {
                    TempData["Erro"] = "Apenas Diretores de Curso podem editar alunos.";
                    return RedirectToAction(nameof(Index));
                }
                vm.CursoId = professor.CursoId;
                ModelState.Remove(nameof(vm.CursoId));
                ViewBag.CursoFixo = true;
            }

            if (!ModelState.IsValid)
            {
                vm.Cursos = await GetCursosSelectList();
                return View(vm);
            }

            if (await _context.Alunos.AnyAsync(a => a.NumeroAluno == vm.NumeroAluno && a.Id != id))
            {
                ModelState.AddModelError("NumeroAluno", "Já existe um aluno com este número.");
                vm.Cursos = await GetCursosSelectList();
                return View(vm);
            }

            if (await _context.Alunos.AnyAsync(a => a.NIF == vm.NIF && a.Id != id))
            {
                ModelState.AddModelError("NIF", "Já existe um aluno com este NIF.");
                vm.Cursos = await GetCursosSelectList();
                return View(vm);
            }

            if (!vm.Ativo && aluno.Ativo &&
                await _context.Estagios.AnyAsync(e => e.AlunoId == id && e.Estado == EstadoEstagio.Ativo))
            {
                ModelState.AddModelError("Ativo", "Não é possível desativar o aluno enquanto tiver um estágio ativo.");
                vm.Cursos = await GetCursosSelectList();
                return View(vm);
            }

            var editOk = await ContaIdentityService.ExecutarEmTransacaoAsync(_context, async () =>
            {
                var sync = await _contaIdentity.SincronizarAsync(aluno.ApplicationUserId, vm.Email, vm.Ativo);
                if (!sync.Sucesso)
                {
                    ModelState.AddModelError(sync.ErroEmail != null ? "Email" : "", sync.ErroEmail ?? sync.ErroGeral!);
                    return false;
                }

                aluno.Nome = vm.Nome;
                aluno.Email = vm.Email;
                aluno.Telefone = vm.Telefone;
                aluno.NIF = vm.NIF;
                aluno.NumeroAluno = vm.NumeroAluno;
                aluno.Turma = vm.Turma;
                aluno.CursoId = vm.CursoId;
                aluno.Ativo = vm.Ativo;

                await _context.SaveChangesAsync();
                return true;
            });

            if (!editOk)
            {
                vm.Cursos = await GetCursosSelectList();
                return View(vm);
            }

            await _auditoria.RegistarAsync("Editar", "Aluno", aluno.Id, $"Aluno '{aluno.Nome}' editado");

            TempData["Sucesso"] = $"Aluno {aluno.Nome} atualizado com sucesso!";
            return RedirectToAction(nameof(Index));
        }

        // POST: Alunos/Delete/5
        [HttpPost, ActionName("Delete")]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> DeleteConfirmed(int id)
        {
            var aluno = await _context.Alunos.FindAsync(id);
            if (aluno == null) return NotFound();

            if (EhApenasProfessor())
            {
                var professor = await ObterProfessorAtualAsync();
                if (professor == null || aluno.CursoId != professor.CursoId) return Forbid();
                if (!professor.DiretorCurso)
                {
                    TempData["Erro"] = "Apenas Diretores de Curso podem desativar alunos.";
                    return RedirectToAction(nameof(Index));
                }
            }

            if (await _context.Estagios.AnyAsync(e => e.AlunoId == id && e.Estado == EstadoEstagio.Ativo))
            {
                TempData["Erro"] = $"Não é possível desativar o aluno {aluno.Nome} porque tem um estágio ativo.";
                return RedirectToAction(nameof(Index));
            }

            await _contaIdentity.BloquearContaAsync(aluno.ApplicationUserId);

            aluno.Ativo = false;
            await _context.SaveChangesAsync();

            await _auditoria.RegistarAsync("Desativar", "Aluno", aluno.Id, $"Aluno '{aluno.Nome}' desativado");

            TempData["Sucesso"] = $"Aluno {aluno.Nome} desativado com sucesso!";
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

        private async Task<Professor?> ObterProfessorAtualAsync()
        {
            if (!EhApenasProfessor()) return null;
            var userId = User.FindFirstValue(ClaimTypes.NameIdentifier);
            if (string.IsNullOrEmpty(userId)) return null;

            return await _context.Professores
                .AsNoTracking()
                .FirstOrDefaultAsync(p => p.ApplicationUserId == userId && p.Ativo);
        }
    }
}
