using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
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
    public class EstagiosController : Controller
    {
        private readonly ApplicationDbContext _context;
        private readonly NotificacaoService _notificacaoService;
        private readonly AuditoriaService _auditoria;
        private readonly IEmailService _emailService;

        public EstagiosController(
            ApplicationDbContext context,
            NotificacaoService notificacaoService,
            AuditoriaService auditoria,
            IEmailService emailService)
        {
            _context = context;
            _notificacaoService = notificacaoService;
            _auditoria = auditoria;
            _emailService = emailService;
        }

        private bool EhApenasProfessor() =>
            User.IsInRole("Professor") && !User.IsInRole("Administrador");

        // GET: Estagios
        public async Task<IActionResult> Index(string? pesquisa, EstadoEstagio? estado, int? pagina)
        {
            var query = _context.Estagios
                .AsNoTracking()
                .Include(e => e.Aluno)
                .Include(e => e.Empresa)
                .Include(e => e.Professor)
                .AsQueryable();

            if (EhApenasProfessor())
            {
                var professor = await ObterProfessorAtualAsync();
                if (professor == null) return Forbid();

                // Diretor de Curso vê os estágios do seu curso; professor normal só os seus.
                query = professor.DiretorCurso
                    ? query.Where(e => e.ProfessorId == professor.Id || e.Aluno.CursoId == professor.CursoId)
                    : query.Where(e => e.ProfessorId == professor.Id);

                ViewBag.EhDiretorCurso = professor.DiretorCurso;
            }

            query = query.FiltrarContem(_context, pesquisa, e => e.Aluno.Nome, e => e.Empresa.Nome);

            if (estado.HasValue)
                query = query.Where(e => e.Estado == estado);

            ViewBag.Pesquisa = pesquisa;
            ViewBag.Estado = estado;
            ViewBag.Estados = new SelectList(
                Enum.GetValues<EstadoEstagio>()
                    .Select(e => new { Value = (int)e, Text = e.ToString() }),
                "Value", "Text");

            return View(await PaginatedList<Estagio>.CreateAsync(
                query.OrderByDescending(e => e.DataInicio), pagina ?? 1, 15));
        }

        // GET: Estagios/Details/5
        public async Task<IActionResult> Details(int id)
        {
            var estagio = await _context.Estagios
                .AsNoTracking()
                .Include(e => e.Aluno).ThenInclude(a => a.Curso)
                .Include(e => e.Empresa)
                .Include(e => e.Professor)
                .Include(e => e.RegistoHoras)
                .Include(e => e.Relatorios)
                .Include(e => e.Avaliacao)
                .AsSplitQuery()
                .FirstOrDefaultAsync(e => e.Id == id);

            if (estagio == null) return NotFound();

            if (EhApenasProfessor())
            {
                var professor = await ObterProfessorAtualAsync();
                if (professor == null) return Forbid();

                var ehOrientador = estagio.ProfessorId == professor.Id;
                var ehDcDoCurso = professor.DiretorCurso && estagio.Aluno?.CursoId == professor.CursoId;
                if (!ehOrientador && !ehDcDoCurso)
                    return Forbid();

                ViewBag.EhDiretorCurso = ehDcDoCurso;
            }

            return View(estagio);
        }

        // GET: Estagios/Create
        [Authorize(Roles = "Professor")]
        public async Task<IActionResult> Create()
        {
            var professor = await ObterProfessorDCAsync();
            if (professor == null)
            {
                TempData["Erro"] = "Apenas Diretores de Curso podem criar estágios.";
                return RedirectToAction(nameof(Index));
            }

            var vm = new EstagioViewModel
            {
                DataInicio = DateTime.Today,
                DataFim = DateTime.Today.AddMonths(3),
                ProfessorId = professor.Id
            };

            await PopularDropdowns(vm, professor);
            return View(vm);
        }

        // POST: Estagios/Create
        [HttpPost]
        [ValidateAntiForgeryToken]
        [Authorize(Roles = "Professor")]
        public async Task<IActionResult> Create(EstagioViewModel vm)
        {
            var professor = await ObterProfessorDCAsync();
            if (professor == null)
            {
                TempData["Erro"] = "Apenas Diretores de Curso podem criar estágios.";
                return RedirectToAction(nameof(Index));
            }

            // Forçar ProfessorId do DC
            vm.ProfessorId = professor.Id;
            ModelState.Remove(nameof(vm.ProfessorId));

            if (!ModelState.IsValid)
            {
                await PopularDropdowns(vm, professor);
                return View(vm);
            }

            if (vm.DataFim <= vm.DataInicio)
            {
                ModelState.AddModelError("DataFim", "A data de fim deve ser posterior à data de início.");
                await PopularDropdowns(vm, professor);
                return View(vm);
            }

            var aluno = await _context.Alunos.FirstOrDefaultAsync(a => a.Id == vm.AlunoId && a.Ativo);
            if (aluno == null)
            {
                ModelState.AddModelError("AlunoId", "O aluno selecionado não está ativo.");
                await PopularDropdowns(vm, professor);
                return View(vm);
            }

            if (aluno.CursoId != professor.CursoId)
            {
                ModelState.AddModelError("AlunoId", "O aluno não pertence ao seu curso.");
                await PopularDropdowns(vm, professor);
                return View(vm);
            }

            var temEstagioAtivo = await _context.Estagios
                .AnyAsync(e => e.AlunoId == vm.AlunoId &&
                    (e.Estado == EstadoEstagio.Ativo || e.Estado == EstadoEstagio.Pendente));

            if (temEstagioAtivo)
            {
                ModelState.AddModelError("AlunoId", "Este aluno já tem um estágio ativo ou pendente.");
                await PopularDropdowns(vm, professor);
                return View(vm);
            }

            var empresaAtiva = await _context.Empresas.AnyAsync(e => e.Id == vm.EmpresaId && e.Ativa);
            if (!empresaAtiva)
            {
                ModelState.AddModelError("EmpresaId", "A empresa selecionada não está ativa.");
                await PopularDropdowns(vm, professor);
                return View(vm);
            }

            var estagio = new Estagio
            {
                AlunoId = vm.AlunoId,
                EmpresaId = vm.EmpresaId,
                ProfessorId = professor.Id,
                DataInicio = vm.DataInicio,
                DataFim = vm.DataFim,
                LocalEstagio = vm.LocalEstagio,
                TotalHorasPrevistas = vm.TotalHorasPrevistas,
                Observacoes = vm.Observacoes,
                Estado = EstadoEstagio.Pendente
            };

            _context.Estagios.Add(estagio);
            await _context.SaveChangesAsync();

            await _auditoria.RegistarAsync("Criar", "Estagio", estagio.Id,
                $"Estágio #{estagio.Id} criado para aluno '{aluno.Nome}' (Empresa #{estagio.EmpresaId})");

            TempData["Sucesso"] = "Estágio criado com sucesso!";
            return RedirectToAction(nameof(Index));
        }

        // GET: Estagios/Edit/5
        public async Task<IActionResult> Edit(int id)
        {
            var estagio = await _context.Estagios.FindAsync(id);
            if (estagio == null) return NotFound();

            var (temAcesso, professor) = await VerificarAcessoMutacaoAsync(estagio.AlunoId);
            if (!temAcesso) return Forbid();

            if (estagio.Estado == EstadoEstagio.Concluido ||
                estagio.Estado == EstadoEstagio.Cancelado)
            {
                TempData["Erro"] = "Não é possível editar um estágio concluído ou cancelado.";
                return RedirectToAction(nameof(Index));
            }

            var vm = new EstagioViewModel
            {
                Id = estagio.Id,
                AlunoId = estagio.AlunoId,
                EmpresaId = estagio.EmpresaId,
                ProfessorId = estagio.ProfessorId,
                DataInicio = estagio.DataInicio,
                DataFim = estagio.DataFim,
                LocalEstagio = estagio.LocalEstagio,
                TotalHorasPrevistas = estagio.TotalHorasPrevistas,
                Observacoes = estagio.Observacoes,
                Estado = estagio.Estado
            };

            await PopularDropdowns(vm, professor);
            return View(vm);
        }

        // POST: Estagios/Edit/5
        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> Edit(int id, EstagioViewModel vm)
        {
            // Autorização e existência ANTES de validar ModelState ou popular dropdowns
            var estagio = await _context.Estagios.FindAsync(id);
            if (estagio == null) return NotFound();

            var (temAcesso, professor) = await VerificarAcessoMutacaoAsync(estagio.AlunoId);
            if (!temAcesso) return Forbid();

            if (estagio.Estado == EstadoEstagio.Concluido ||
                estagio.Estado == EstadoEstagio.Cancelado)
            {
                TempData["Erro"] = "Não é possível editar um estágio concluído ou cancelado.";
                return RedirectToAction(nameof(Index));
            }

            // O aluno nunca é alterado via edição; o professor só pode ser reatribuído por Admin
            vm.AlunoId = estagio.AlunoId;
            ModelState.Remove(nameof(vm.AlunoId));
            if (!User.IsInRole("Administrador"))
            {
                vm.ProfessorId = estagio.ProfessorId;
                ModelState.Remove(nameof(vm.ProfessorId));
            }

            if (!ModelState.IsValid)
            {
                await PopularDropdowns(vm, professor);
                return View(vm);
            }

            if (vm.DataFim <= vm.DataInicio)
            {
                ModelState.AddModelError("DataFim", "A data de fim deve ser posterior à data de início.");
                await PopularDropdowns(vm, professor);
                return View(vm);
            }

            if (!await _context.Empresas.AnyAsync(e => e.Id == vm.EmpresaId && e.Ativa))
            {
                ModelState.AddModelError("EmpresaId", "A empresa selecionada não existe ou não está ativa.");
                await PopularDropdowns(vm, professor);
                return View(vm);
            }

            if (User.IsInRole("Administrador") &&
                !await _context.Professores.AnyAsync(p => p.Id == vm.ProfessorId && p.Ativo))
            {
                ModelState.AddModelError("ProfessorId", "O professor selecionado não existe ou não está ativo.");
                await PopularDropdowns(vm, professor);
                return View(vm);
            }

            var dataInicioNova = DateOnly.FromDateTime(vm.DataInicio);
            var dataFimNova = DateOnly.FromDateTime(vm.DataFim);
            var registosForaDoPeriodo = await _context.RegistoHoras
                .AnyAsync(r => r.EstagioId == id && (r.Data < dataInicioNova || r.Data > dataFimNova));

            if (registosForaDoPeriodo)
            {
                ModelState.AddModelError("DataInicio", "Existem registos de horas fora do novo período. Ajuste as datas ou remova os registos primeiro.");
                await PopularDropdowns(vm, professor);
                return View(vm);
            }

            estagio.EmpresaId = vm.EmpresaId;
            if (User.IsInRole("Administrador"))
                estagio.ProfessorId = vm.ProfessorId;
            estagio.DataInicio = vm.DataInicio;
            estagio.DataFim = vm.DataFim;
            estagio.LocalEstagio = vm.LocalEstagio;
            estagio.TotalHorasPrevistas = vm.TotalHorasPrevistas;
            estagio.Observacoes = vm.Observacoes;

            await _context.SaveChangesAsync();

            await _auditoria.RegistarAsync("Editar", "Estagio", estagio.Id, $"Estágio #{estagio.Id} editado");

            TempData["Sucesso"] = "Estágio atualizado com sucesso!";
            return RedirectToAction(nameof(Index));
        }

        // POST: Estagios/Ativar/5
        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> Ativar(int id)
        {
            var estagio = await _context.Estagios
                .Include(e => e.Aluno)
                .Include(e => e.Empresa)
                .FirstOrDefaultAsync(e => e.Id == id);
            if (estagio == null) return NotFound();

            var (temAcesso, _) = await VerificarAcessoMutacaoAsync(estagio.AlunoId);
            if (!temAcesso) return Forbid();

            if (estagio.Estado != EstadoEstagio.Pendente)
            {
                TempData["Erro"] = "Apenas estágios pendentes podem ser ativados.";
                return RedirectToAction(nameof(Index));
            }

            estagio.Estado = EstadoEstagio.Ativo;
            await _context.SaveChangesAsync();

            await _auditoria.RegistarAsync("Ativar", "Estagio", estagio.Id, $"Estágio #{estagio.Id} ativado");

            if (!string.IsNullOrEmpty(estagio.Aluno?.ApplicationUserId))
                await _notificacaoService.CriarAsync(estagio.Aluno.ApplicationUserId,
                    "Estágio Ativado", $"O seu estágio na empresa {estagio.Empresa?.Nome} foi ativado.");

            if (!string.IsNullOrEmpty(estagio.Empresa?.ApplicationUserId))
                await _notificacaoService.CriarAsync(estagio.Empresa.ApplicationUserId,
                    "Novo Estágio Ativo", $"O estágio do aluno {estagio.Aluno?.Nome} foi ativado.");

            if (!string.IsNullOrEmpty(estagio.Aluno?.Email))
                await _emailService.EnviarAsync(estagio.Aluno.Email,
                    "SGEEP — Estágio Ativado",
                    EmailTemplates.Envolver(
                        EmailTemplates.Saudacao(estagio.Aluno.Nome) +
                        $"<p>O seu estágio na empresa <strong>{EmailTemplates.Texto(estagio.Empresa?.Nome)}</strong> foi {EmailTemplates.BadgeEstado("ativado", "sucesso")}.</p>" +
                        EmailTemplates.Assinatura()));

            if (!string.IsNullOrEmpty(estagio.Empresa?.EmailTutor))
                await _emailService.EnviarAsync(estagio.Empresa.EmailTutor,
                    "SGEEP — Novo Estágio Ativo",
                    EmailTemplates.Envolver(
                        EmailTemplates.Saudacao(estagio.Empresa?.NomeTutor ?? "Tutor") +
                        $"<p>O estágio do aluno <strong>{EmailTemplates.Texto(estagio.Aluno?.Nome)}</strong> foi {EmailTemplates.BadgeEstado("ativado", "sucesso")}.</p>" +
                        EmailTemplates.Assinatura()));

            TempData["Sucesso"] = "Estágio ativado com sucesso!";
            return RedirectToAction(nameof(Index));
        }

        // POST: Estagios/Cancelar/5
        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> Cancelar(int id)
        {
            var estagio = await _context.Estagios.FindAsync(id);
            if (estagio == null) return NotFound();

            var (temAcesso, _) = await VerificarAcessoMutacaoAsync(estagio.AlunoId);
            if (!temAcesso) return Forbid();

            if (estagio.Estado == EstadoEstagio.Concluido || estagio.Estado == EstadoEstagio.Cancelado)
            {
                TempData["Erro"] = estagio.Estado == EstadoEstagio.Concluido
                    ? "Não é possível cancelar um estágio já concluído."
                    : "Este estágio já se encontra cancelado.";
                return RedirectToAction(nameof(Index));
            }

            estagio.Estado = EstadoEstagio.Cancelado;
            await _context.SaveChangesAsync();

            await _auditoria.RegistarAsync("Cancelar", "Estagio", estagio.Id, $"Estágio #{estagio.Id} cancelado");

            TempData["Sucesso"] = "Estágio cancelado.";
            return RedirectToAction(nameof(Index));
        }

        // GET: Estagios/Concluir/5
        public async Task<IActionResult> Concluir(int id)
        {
            var estagio = await _context.Estagios
                .AsNoTracking()
                .Include(e => e.Aluno)
                .Include(e => e.Empresa)
                .FirstOrDefaultAsync(e => e.Id == id);

            if (estagio == null) return NotFound();

            var (temAcesso, _) = await VerificarAcessoMutacaoAsync(estagio.AlunoId);
            if (!temAcesso) return Forbid();

            if (estagio.Estado != EstadoEstagio.Ativo)
            {
                TempData["Erro"] = "Apenas estágios ativos podem ser concluídos.";
                return RedirectToAction(nameof(Index));
            }

            var erroPrerequisito = await ValidarPrerequisitosConclusaoAsync(estagio);
            if (erroPrerequisito != null)
            {
                TempData["Erro"] = erroPrerequisito;
                return RedirectToAction(nameof(Details), new { id });
            }

            var vm = new AvaliacaoViewModel
            {
                EstagioId = estagio.Id,
                AlunoNome = estagio.Aluno?.Nome,
                EmpresaNome = estagio.Empresa?.Nome
            };

            return View(vm);
        }

        // POST: Estagios/Concluir/5
        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> Concluir(int id, AvaliacaoViewModel vm)
        {
            var estagio = await _context.Estagios
                .Include(e => e.Aluno)
                .Include(e => e.Empresa)
                .FirstOrDefaultAsync(e => e.Id == id);

            if (estagio == null) return NotFound();

            var (temAcesso, _) = await VerificarAcessoMutacaoAsync(estagio.AlunoId);
            if (!temAcesso) return Forbid();

            if (estagio.Estado != EstadoEstagio.Ativo)
            {
                TempData["Erro"] = "Apenas estágios ativos podem ser concluídos.";
                return RedirectToAction(nameof(Index));
            }

            var erroPrerequisito = await ValidarPrerequisitosConclusaoAsync(estagio);
            if (erroPrerequisito != null)
            {
                TempData["Erro"] = erroPrerequisito;
                return RedirectToAction(nameof(Details), new { id });
            }

            if (!ModelState.IsValid)
            {
                vm.EstagioId = estagio.Id;
                vm.AlunoNome = estagio.Aluno?.Nome;
                vm.EmpresaNome = estagio.Empresa?.Nome;
                return View(vm);
            }

            var avaliacao = new Avaliacao
            {
                EstagioId = estagio.Id,
                NotaFinal = vm.NotaFinal,
                NotaAssiduidade = vm.NotaAssiduidade,
                NotaDesempenho = vm.NotaDesempenho,
                NotaRelatorio = vm.NotaRelatorio,
                Comentarios = vm.Comentarios,
                DataAvaliacao = DateTime.UtcNow
            };

            _context.Avaliacoes.Add(avaliacao);
            estagio.Estado = EstadoEstagio.Concluido;
            await _context.SaveChangesAsync();

            if (!string.IsNullOrEmpty(estagio.Aluno?.ApplicationUserId))
                await _notificacaoService.CriarAsync(estagio.Aluno.ApplicationUserId,
                    "Estágio Concluído", $"O seu estágio foi concluído com nota final de {vm.NotaFinal:F1}.");

            if (!string.IsNullOrEmpty(estagio.Aluno?.Email))
                await _emailService.EnviarAsync(estagio.Aluno.Email,
                    "SGEEP — Estágio Concluído",
                    EmailTemplates.Envolver(
                        EmailTemplates.Saudacao(estagio.Aluno.Nome) +
                        $"<p>O seu estágio na empresa <strong>{EmailTemplates.Texto(estagio.Empresa?.Nome)}</strong> foi {EmailTemplates.BadgeEstado("concluído", "sucesso")}.</p>" +
                        EmailTemplates.TabelaInfo("Nota Final", $"{vm.NotaFinal:F1}", "#111111", "24px") +
                        EmailTemplates.Assinatura()));

            await _auditoria.RegistarAsync("Concluir", "Estagio", estagio.Id, $"Estágio #{estagio.Id} concluído com nota final {vm.NotaFinal:F1}");

            TempData["Sucesso"] = "Estágio concluído e avaliação registada com sucesso!";
            return RedirectToAction(nameof(Details), new { id = estagio.Id });
        }

        private async Task<string?> ValidarPrerequisitosConclusaoAsync(Estagio estagio)
        {
            if (await _context.Avaliacoes.AnyAsync(a => a.EstagioId == estagio.Id))
                return "Este estágio já tem uma avaliação registada.";

            if (estagio.DataFim.Date > DateTime.Today)
                return $"Não é possível concluir o estágio antes da data de fim ({estagio.DataFim:dd/MM/yyyy}).";

            var horasValidadas = await _context.RegistoHoras
                .AsNoTracking()
                .Where(r => r.EstagioId == estagio.Id && r.Estado == EstadoHoras.Validado)
                .ToListAsync();
            var totalHorasValidadas = horasValidadas.Sum(r => r.TotalHoras);

            if (totalHorasValidadas < estagio.TotalHorasPrevistas)
                return $"O aluno tem apenas {totalHorasValidadas:F1}h validadas de {estagio.TotalHorasPrevistas}h previstas. Não é possível concluir o estágio sem atingir o mínimo de horas.";

            var temRelatorioAprovado = await _context.Relatorios
                .AnyAsync(r => r.EstagioId == estagio.Id && r.Estado == EstadoRelatorio.Aprovado);

            if (!temRelatorioAprovado)
                return "Não é possível concluir o estágio sem pelo menos um relatório aprovado.";

            return null;
        }

        // Acesso a mutações (Edit/Ativar/Cancelar/Concluir): Admin ou DC ativo do mesmo curso
        private async Task<(bool TemAcesso, Professor? Professor)> VerificarAcessoMutacaoAsync(int estagioAlunoId)
        {
            if (!EhApenasProfessor()) return (true, null);

            var professor = await ObterProfessorAtualAsync();
            if (professor == null || !professor.DiretorCurso) return (false, null);

            var cursoAluno = await _context.Alunos
                .AsNoTracking()
                .Where(a => a.Id == estagioAlunoId)
                .Select(a => (int?)a.CursoId)
                .FirstOrDefaultAsync();

            return (cursoAluno == professor.CursoId, professor);
        }

        private async Task<Professor?> ObterProfessorAtualAsync()
        {
            var userId = User.FindFirstValue(ClaimTypes.NameIdentifier);
            if (string.IsNullOrEmpty(userId)) return null;

            return await _context.Professores
                .AsNoTracking()
                .FirstOrDefaultAsync(p => p.ApplicationUserId == userId && p.Ativo);
        }

        private async Task<Professor?> ObterProfessorDCAsync()
        {
            var professor = await ObterProfessorAtualAsync();
            return professor is { DiretorCurso: true } ? professor : null;
        }

        private async Task PopularDropdowns(EstagioViewModel vm, Professor? professorAtual)
        {
            IQueryable<Aluno> alunosQuery = _context.Alunos
                .AsNoTracking()
                .Include(a => a.Curso)
                .Where(a => a.Ativo);

            if (EhApenasProfessor())
            {
                // Fail-closed: nunca expor alunos de outros cursos se o professor não existir
                if (professorAtual == null)
                {
                    vm.Alunos = Array.Empty<SelectListItem>();
                    vm.Empresas = Array.Empty<SelectListItem>();
                    vm.Professores = Array.Empty<SelectListItem>();
                    return;
                }
                alunosQuery = alunosQuery.Where(a => a.CursoId == professorAtual.CursoId);
            }

            vm.Alunos = await alunosQuery
                .OrderBy(a => a.Nome)
                .Select(a => new SelectListItem
                {
                    Value = a.Id.ToString(),
                    Text = $"{a.Nome} — {a.Curso.Nome} ({a.Turma})"
                })
                .ToListAsync();

            vm.Empresas = await _context.Empresas
                .AsNoTracking()
                .Where(e => e.Ativa)
                .OrderBy(e => e.Nome)
                .Select(e => new SelectListItem
                {
                    Value = e.Id.ToString(),
                    Text = e.Nome
                })
                .ToListAsync();

            vm.Professores = await _context.Professores
                .AsNoTracking()
                .Where(p => p.Ativo)
                .Include(p => p.Curso)
                .OrderBy(p => p.Nome)
                .Select(p => new SelectListItem
                {
                    Value = p.Id.ToString(),
                    Text = $"{p.Nome} — {p.Curso.Nome}"
                })
                .ToListAsync();
        }
    }
}