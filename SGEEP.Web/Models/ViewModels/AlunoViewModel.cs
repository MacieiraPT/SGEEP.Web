using Microsoft.AspNetCore.Mvc.Rendering;
using System.ComponentModel.DataAnnotations;
using SGEEP.Web.Validation;

namespace SGEEP.Web.Models.ViewModels
{
    public class AlunoViewModel
    {
        public int Id { get; set; }

        [Required(ErrorMessage = "O nome é obrigatório")]
        [MaxLength(100)]
        [Display(Name = "Nome Completo")]
        public string Nome { get; set; } = string.Empty;

        [Required(ErrorMessage = "O email é obrigatório")]
        [EmailAddress(ErrorMessage = "Email inválido")]
        [MaxLength(100)]
        [Display(Name = "Email")]
        public string Email { get; set; } = string.Empty;

        [Phone(ErrorMessage = "Telefone inválido")]
        [MaxLength(20)]
        [Display(Name = "Telefone")]
        public string? Telefone { get; set; }

        [Required(ErrorMessage = "O NIF é obrigatório")]
        [NifValidation]
        [Display(Name = "NIF")]
        public string NIF { get; set; } = string.Empty;

        [Required(ErrorMessage = "O número de aluno é obrigatório")]
        [MaxLength(20)]
        [Display(Name = "Número de Aluno")]
        public string NumeroAluno { get; set; } = string.Empty;

        [Required(ErrorMessage = "A turma é obrigatória")]
        [MaxLength(10)]
        [Display(Name = "Turma")]
        public string Turma { get; set; } = string.Empty;

        [Required(ErrorMessage = "O curso é obrigatório")]
        [Range(1, int.MaxValue, ErrorMessage = "O curso é obrigatório")]
        [Display(Name = "Curso")]
        public int CursoId { get; set; }

        [Display(Name = "Ativo")]
        public bool Ativo { get; set; } = true;

        public IEnumerable<SelectListItem> Cursos { get; set; } = new List<SelectListItem>();
    }
}