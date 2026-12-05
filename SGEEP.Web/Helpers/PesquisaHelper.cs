using System.Linq.Expressions;
using Microsoft.EntityFrameworkCore;

namespace SGEEP.Web.Helpers
{
    /// <summary>
    /// Helper de pesquisa case-insensitive compatível com PostgreSQL (via
    /// <c>EF.Functions.ILike</c> com escape de wildcards) e com o provider
    /// EF Core InMemory usado nos testes unitários.
    /// </summary>
    public static class PesquisaHelper
    {
        public static string EscaparLike(string termo) =>
            termo
                .Replace("\\", "\\\\", StringComparison.Ordinal)
                .Replace("%", "\\%", StringComparison.Ordinal)
                .Replace("_", "\\_", StringComparison.Ordinal);

        public static string PadraoContem(string termo) => $"%{EscaparLike(termo.Trim())}%";

        public static bool UsarILike(DbContext context) =>
            string.Equals(context.Database.ProviderName, "Npgsql.EntityFrameworkCore.PostgreSQL", StringComparison.Ordinal);

        public static IQueryable<T> FiltrarContem<T>(
            this IQueryable<T> query,
            DbContext context,
            string? termo,
            params Expression<Func<T, string?>>[] seletores)
        {
            if (string.IsNullOrWhiteSpace(termo) || seletores.Length == 0)
                return query;

            var parametro = Expression.Parameter(typeof(T), "x");
            Expression? combinado = null;

            if (UsarILike(context))
            {
                var padrao = Expression.Constant(PadraoContem(termo));
                var escape = Expression.Constant("\\");
                var functions = Expression.Constant(EF.Functions);
                var iLikeMethod = typeof(NpgsqlDbFunctionsExtensions).GetMethod(
                    nameof(NpgsqlDbFunctionsExtensions.ILike),
                    new[] { typeof(DbFunctions), typeof(string), typeof(string), typeof(string) })!;

                foreach (var seletor in seletores)
                {
                    var acesso = SubstituirParametro(seletor.Body, seletor.Parameters[0], parametro);
                    var naoNulo = Expression.NotEqual(acesso, Expression.Constant(null, typeof(string)));
                    var chamada = Expression.Call(iLikeMethod, functions, acesso, padrao, escape);
                    var condicao = Expression.AndAlso(naoNulo, chamada);
                    combinado = combinado == null ? condicao : Expression.OrElse(combinado, condicao);
                }
            }
            else
            {
                var termoLower = Expression.Constant(termo.Trim().ToLowerInvariant());
                var toLowerMethod = typeof(string).GetMethod(nameof(string.ToLower), Type.EmptyTypes)!;
                var containsMethod = typeof(string).GetMethod(nameof(string.Contains), new[] { typeof(string) })!;

                foreach (var seletor in seletores)
                {
                    var acesso = SubstituirParametro(seletor.Body, seletor.Parameters[0], parametro);
                    var naoNulo = Expression.NotEqual(acesso, Expression.Constant(null, typeof(string)));
                    var chamada = Expression.Call(Expression.Call(acesso, toLowerMethod), containsMethod, termoLower);
                    var condicao = Expression.AndAlso(naoNulo, chamada);
                    combinado = combinado == null ? condicao : Expression.OrElse(combinado, condicao);
                }
            }

            return query.Where(Expression.Lambda<Func<T, bool>>(combinado!, parametro));
        }

        private static Expression SubstituirParametro(Expression body, ParameterExpression origem, ParameterExpression destino) =>
            new ParameterReplacer(origem, destino).Visit(body);

        private sealed class ParameterReplacer : ExpressionVisitor
        {
            private readonly ParameterExpression _origem;
            private readonly ParameterExpression _destino;

            public ParameterReplacer(ParameterExpression origem, ParameterExpression destino)
            {
                _origem = origem;
                _destino = destino;
            }

            protected override Expression VisitParameter(ParameterExpression node) =>
                node == _origem ? _destino : base.VisitParameter(node);
        }
    }
}
