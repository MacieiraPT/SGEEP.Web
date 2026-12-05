using System.Security.Claims;
using ClosedXML.Excel;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using QuestPDF.Fluent;
using QuestPDF.Helpers;
using SGEEP.Core.Entities;
using SGEEP.Infrastructure.Data;

namespace SGEEP.Web.Controllers
{
    [Authorize(Roles = "Administrador,Professor")]
    public class ExportController : Controller
    {
        private readonly ApplicationDbContext _context;

        // Paleta alinhada com DESIGN.md (monocromática Cal.com)
        private static readonly XLColor ExcelHeaderBg = XLColor.FromHtml("#F5F5F5");
        private static readonly XLColor ExcelHeaderText = XLColor.FromHtml("#111111");
        private static readonly XLColor ExcelBorder = XLColor.FromHtml("#E5E7EB");

        public ExportController(ApplicationDbContext context)
        {
            _context = context;
        }

        private bool EhApenasProfessor() =>
            User.IsInRole("Professor") && !User.IsInRole("Administrador");

        private async Task<Professor?> ObterProfessorAtivoAsync()
        {
            var userId = User.FindFirstValue(ClaimTypes.NameIdentifier);
            if (string.IsNullOrEmpty(userId)) return null;

            return await _context.Professores
                .AsNoTracking()
                .FirstOrDefaultAsync(p => p.ApplicationUserId == userId && p.Ativo);
        }

        private static void EstilizarCabecalhoExcel(IXLWorksheet ws, string[] headers)
        {
            for (int i = 0; i < headers.Length; i++)
            {
                var cell = ws.Cell(1, i + 1);
                cell.Value = headers[i];
                cell.Style.Font.Bold = true;
                cell.Style.Font.FontColor = ExcelHeaderText;
                cell.Style.Fill.BackgroundColor = ExcelHeaderBg;
                cell.Style.Border.BottomBorder = XLBorderStyleValues.Thin;
                cell.Style.Border.BottomBorderColor = ExcelBorder;
            }
        }

        // GET: Export/EstagiosExcel
        public async Task<IActionResult> EstagiosExcel()
        {
            var query = _context.Estagios
                .AsNoTracking()
                .Include(e => e.Aluno).ThenInclude(a => a.Curso)
                .Include(e => e.Empresa)
                .Include(e => e.Professor)
                .AsQueryable();

            if (EhApenasProfessor())
            {
                var professor = await ObterProfessorAtivoAsync();
                if (professor == null) return Forbid();
                query = query.Where(e => e.ProfessorId == professor.Id);
            }

            var estagios = await query.OrderByDescending(e => e.DataInicio).ToListAsync();

            using var workbook = new XLWorkbook();
            var ws = workbook.Worksheets.Add("Estágios");

            var headers = new[] { "ID", "Aluno", "Curso", "Empresa", "Professor", "Início", "Fim", "Horas Previstas", "Estado" };
            EstilizarCabecalhoExcel(ws, headers);

            int row = 2;
            foreach (var e in estagios)
            {
                ws.Cell(row, 1).Value = e.Id;
                ws.Cell(row, 2).Value = e.Aluno?.Nome ?? "";
                ws.Cell(row, 3).Value = e.Aluno?.Curso?.Nome ?? "";
                ws.Cell(row, 4).Value = e.Empresa?.Nome ?? "";
                ws.Cell(row, 5).Value = e.Professor?.Nome ?? "";
                ws.Cell(row, 6).Value = e.DataInicio.ToString("dd/MM/yyyy");
                ws.Cell(row, 7).Value = e.DataFim.ToString("dd/MM/yyyy");
                ws.Cell(row, 8).Value = e.TotalHorasPrevistas;
                ws.Cell(row, 9).Value = e.Estado.ToString();
                row++;
            }

            ws.Columns().AdjustToContents();

            using var stream = new MemoryStream();
            workbook.SaveAs(stream);
            return File(stream.ToArray(),
                "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet",
                $"estagios_{DateTime.Now:yyyyMMdd}.xlsx");
        }

        // GET: Export/EstagiosPdf
        public async Task<IActionResult> EstagiosPdf()
        {
            var query = _context.Estagios
                .AsNoTracking()
                .Include(e => e.Aluno).ThenInclude(a => a.Curso)
                .Include(e => e.Empresa)
                .Include(e => e.Professor)
                .AsQueryable();

            if (EhApenasProfessor())
            {
                var professor = await ObterProfessorAtivoAsync();
                if (professor == null) return Forbid();
                query = query.Where(e => e.ProfessorId == professor.Id);
            }

            var estagios = await query.OrderByDescending(e => e.DataInicio).ToListAsync();

            var document = Document.Create(container =>
            {
                container.Page(page =>
                {
                    page.Size(PageSizes.A4.Landscape());
                    page.Margin(30);
                    page.DefaultTextStyle(x => x.FontSize(9).FontColor("#374151"));

                    page.Header().BorderBottom(1).BorderColor("#E5E7EB").PaddingBottom(8)
                        .Text("SGEEP — Lista de Estágios")
                        .SemiBold().FontSize(16).FontColor("#111111");

                    page.Content().PaddingVertical(10).Table(table =>
                    {
                        table.ColumnsDefinition(columns =>
                        {
                            columns.RelativeColumn(2);    // Aluno
                            columns.RelativeColumn(1.5f); // Curso
                            columns.RelativeColumn(2);    // Empresa
                            columns.RelativeColumn(1.5f); // Professor
                            columns.RelativeColumn(1);    // Início
                            columns.RelativeColumn(1);    // Fim
                            columns.RelativeColumn(0.8f); // Estado
                        });

                        table.Header(header =>
                        {
                            foreach (var h in new[] { "Aluno", "Curso", "Empresa", "Professor", "Início", "Fim", "Estado" })
                            {
                                header.Cell().Background("#F5F5F5").BorderBottom(1).BorderColor("#E5E7EB").Padding(5)
                                    .Text(h).SemiBold().FontSize(9).FontColor("#111111");
                            }
                        });

                        foreach (var e in estagios)
                        {
                            table.Cell().BorderBottom(1).BorderColor("#E5E7EB").Padding(4).Text(e.Aluno?.Nome ?? "");
                            table.Cell().BorderBottom(1).BorderColor("#E5E7EB").Padding(4).Text(e.Aluno?.Curso?.Nome ?? "");
                            table.Cell().BorderBottom(1).BorderColor("#E5E7EB").Padding(4).Text(e.Empresa?.Nome ?? "");
                            table.Cell().BorderBottom(1).BorderColor("#E5E7EB").Padding(4).Text(e.Professor?.Nome ?? "");
                            table.Cell().BorderBottom(1).BorderColor("#E5E7EB").Padding(4).Text(e.DataInicio.ToString("dd/MM/yyyy"));
                            table.Cell().BorderBottom(1).BorderColor("#E5E7EB").Padding(4).Text(e.DataFim.ToString("dd/MM/yyyy"));
                            table.Cell().BorderBottom(1).BorderColor("#E5E7EB").Padding(4).Text(e.Estado.ToString());
                        }
                    });

                    page.Footer().AlignCenter().Text(x =>
                    {
                        x.DefaultTextStyle(s => s.FontSize(8).FontColor("#6B7280"));
                        x.Span("Gerado em ");
                        x.Span(DateTime.Now.ToString("dd/MM/yyyy HH:mm"));
                        x.Span(" — Página ");
                        x.CurrentPageNumber();
                        x.Span(" de ");
                        x.TotalPages();
                    });
                });
            });

            var pdf = document.GeneratePdf();
            return File(pdf, "application/pdf", $"estagios_{DateTime.Now:yyyyMMdd}.pdf");
        }

        // GET: Export/AlunosExcel
        public async Task<IActionResult> AlunosExcel()
        {
            var query = _context.Alunos
                .AsNoTracking()
                .Include(a => a.Curso)
                .AsQueryable();

            if (EhApenasProfessor())
            {
                var professor = await ObterProfessorAtivoAsync();
                if (professor == null) return Forbid();
                query = query.Where(a => a.CursoId == professor.CursoId);
            }

            var alunos = await query.OrderBy(a => a.Nome).ToListAsync();

            using var workbook = new XLWorkbook();
            var ws = workbook.Worksheets.Add("Alunos");

            var headers = new[] { "ID", "Nome", "Email", "NIF", "Curso", "Turma", "Ativo" };
            EstilizarCabecalhoExcel(ws, headers);

            int row = 2;
            foreach (var a in alunos)
            {
                ws.Cell(row, 1).Value = a.Id;
                ws.Cell(row, 2).Value = a.Nome;
                ws.Cell(row, 3).Value = a.Email;
                ws.Cell(row, 4).Value = a.NIF;
                ws.Cell(row, 5).Value = a.Curso?.Nome ?? "";
                ws.Cell(row, 6).Value = a.Turma ?? "";
                ws.Cell(row, 7).Value = a.Ativo ? "Sim" : "Não";
                row++;
            }

            ws.Columns().AdjustToContents();

            using var stream = new MemoryStream();
            workbook.SaveAs(stream);
            return File(stream.ToArray(),
                "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet",
                $"alunos_{DateTime.Now:yyyyMMdd}.xlsx");
        }

        // GET: Export/EmpresasExcel
        public async Task<IActionResult> EmpresasExcel()
        {
            if (EhApenasProfessor() && await ObterProfessorAtivoAsync() == null)
                return Forbid();

            var empresas = await _context.Empresas
                .AsNoTracking()
                .OrderBy(e => e.Nome)
                .ToListAsync();

            using var workbook = new XLWorkbook();
            var ws = workbook.Worksheets.Add("Empresas");

            var headers = new[] { "ID", "Nome", "NIF", "Morada", "Cidade", "Setor", "Tutor", "Email Tutor", "Ativa" };
            EstilizarCabecalhoExcel(ws, headers);

            int row = 2;
            foreach (var e in empresas)
            {
                ws.Cell(row, 1).Value = e.Id;
                ws.Cell(row, 2).Value = e.Nome;
                ws.Cell(row, 3).Value = e.NIF;
                ws.Cell(row, 4).Value = e.Morada;
                ws.Cell(row, 5).Value = e.Cidade;
                ws.Cell(row, 6).Value = e.Setor ?? "";
                ws.Cell(row, 7).Value = e.NomeTutor;
                ws.Cell(row, 8).Value = e.EmailTutor;
                ws.Cell(row, 9).Value = e.Ativa ? "Sim" : "Não";
                row++;
            }

            ws.Columns().AdjustToContents();

            using var stream = new MemoryStream();
            workbook.SaveAs(stream);
            return File(stream.ToArray(),
                "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet",
                $"empresas_{DateTime.Now:yyyyMMdd}.xlsx");
        }
    }
}
