using System.Security.Cryptography;

namespace SGEEP.Web.Helpers
{
    public static class PasswordGenerator
    {
        // Exclui glifos visualmente semelhantes (O/0, I/l/1) para manter
        // legibilidade quando a password temporária é entregue por email.
        private const string Upper = "ABCDEFGHJKLMNPQRSTUVWXYZ";
        private const string Lower = "abcdefghijkmnpqrstuvwxyz";
        private const string Digits = "23456789";
        private const string Special = "!@#$%";
        private const string All = Upper + Lower + Digits + Special;

        public static string GerarTemporaria(int comprimento = 12)
        {
            if (comprimento < 8) comprimento = 8;

            var chars = new char[comprimento];

            // Garante pelo menos um carácter de cada classe sem viés de módulo.
            chars[0] = Upper[RandomNumberGenerator.GetInt32(Upper.Length)];
            chars[1] = Lower[RandomNumberGenerator.GetInt32(Lower.Length)];
            chars[2] = Digits[RandomNumberGenerator.GetInt32(Digits.Length)];
            chars[3] = Special[RandomNumberGenerator.GetInt32(Special.Length)];

            for (int i = 4; i < comprimento; i++)
                chars[i] = All[RandomNumberGenerator.GetInt32(All.Length)];

            // Baralhamento Fisher–Yates criptograficamente uniforme.
            for (int i = chars.Length - 1; i > 0; i--)
            {
                var j = RandomNumberGenerator.GetInt32(i + 1);
                (chars[i], chars[j]) = (chars[j], chars[i]);
            }

            return new string(chars);
        }
    }
}
