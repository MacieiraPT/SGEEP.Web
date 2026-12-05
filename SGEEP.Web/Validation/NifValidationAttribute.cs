using System.ComponentModel.DataAnnotations;
using System.Text.RegularExpressions;

namespace SGEEP.Web.Validation
{
    public partial class NifValidationAttribute : ValidationAttribute
    {
        [GeneratedRegex(@"^\d{9}$")]
        private static partial Regex NoveDigitosRegex();

        /// <summary>
        /// Valida um NIF português (9 dígitos, prefixo válido e dígito de controlo módulo 11).
        /// Rejeita prefixos 0 e 4x exceto 45 (pessoas singulares não residentes — histórico AT).
        /// </summary>
        public static bool EhValido(string? valor) => ValidarMensagem(valor) == null;

        public static string? ValidarMensagem(string? valor)
        {
            if (string.IsNullOrWhiteSpace(valor))
                return "O NIF é obrigatório";

            var nif = valor.Trim();

            if (!NoveDigitosRegex().IsMatch(nif))
                return "O NIF deve ter exatamente 9 dígitos numéricos";

            // Primeiro dígito válido: 1, 2, 3, 5, 6, 7, 8, 9 (e prefixo 45 para não residentes)
            var primeiroDigito = nif[0];
            if (!"12356789".Contains(primeiroDigito) && !nif.StartsWith("45", StringComparison.Ordinal))
                return "NIF inválido";

            // Algoritmo de validação módulo 11 do NIF português
            var soma = 0;
            for (int i = 0; i < 8; i++)
                soma += (nif[i] - '0') * (9 - i);

            var resto = soma % 11;
            var digitoControlo = resto < 2 ? 0 : 11 - resto;

            if (digitoControlo != (nif[8] - '0'))
                return "NIF inválido — verifique os dígitos";

            return null;
        }

        protected override ValidationResult? IsValid(object? value, ValidationContext validationContext)
        {
            var erro = ValidarMensagem(value?.ToString());
            return erro == null ? ValidationResult.Success : new ValidationResult(erro);
        }
    }
}