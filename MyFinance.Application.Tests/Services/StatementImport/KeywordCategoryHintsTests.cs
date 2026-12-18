using MyFinance.Application.Services.StatementImport;

namespace MyFinance.Application.Tests.Services.StatementImport;

public class KeywordCategoryHintsTests
{
    private static Dictionary<string, Guid> Categories(params string[] names) =>
        names.ToDictionary(n => n, _ => Guid.NewGuid(), StringComparer.OrdinalIgnoreCase);

    [Fact]
    public void Resolve_ReconheceOComercianteQuandoOUsuarioTemACategoria()
    {
        var categories = Categories("Alimentação", "Transporte");

        var id = KeywordCategoryHints.Resolve(StatementTextNormalizer.Normalize("IFD*IFOOD CLUB   Osasco   BRA"), categories);

        Assert.Equal(categories["Alimentação"], id);
    }

    [Fact]
    public void Resolve_PrefereACategoriaMaisEspecificaQuandoOUsuarioATem()
    {
        var categories = Categories("Alimentação", "Delivery");

        var id = KeywordCategoryHints.Resolve("IFOOD", categories);

        Assert.Equal(categories["Delivery"], id);
    }

    [Fact]
    public void Resolve_NuncaInventaCategoriaQueOUsuarioNaoTem()
    {
        Assert.Null(KeywordCategoryHints.Resolve("IFOOD", Categories("Transporte")));
    }

    [Fact]
    public void Resolve_UberEatsEComidaENaoTransporte()
    {
        var categories = Categories("Alimentação", "Transporte");

        var id = KeywordCategoryHints.Resolve(StatementTextNormalizer.Normalize("UBER *EATS"), categories);

        Assert.Equal(categories["Alimentação"], id);
    }

    [Fact]
    public void Resolve_CorrespondeSoAPalavraInteira()
    {
        // "MERCADOLIVRE" não é "MERCADO".
        Assert.Null(KeywordCategoryHints.Resolve("MERCADOLIVRE PEDIDO", Categories("Supermercado")));
    }

    [Fact]
    public void Resolve_IgnoraAcentoECaixaNoNomeDaCategoria()
    {
        var categories = Categories("FARMACIA");

        Assert.Equal(categories["FARMACIA"], KeywordCategoryHints.Resolve("DROGASIL 1234", categories));
    }

    [Fact]
    public void Resolve_SemDicaOuSemCategoriasDevolveNulo()
    {
        Assert.Null(KeywordCategoryHints.Resolve("ESTABELECIMENTO INEDITO", Categories("Transporte")));
        Assert.Null(KeywordCategoryHints.Resolve("IFOOD", new Dictionary<string, Guid>()));
        Assert.Null(KeywordCategoryHints.Resolve(string.Empty, Categories("Transporte")));
    }
}
