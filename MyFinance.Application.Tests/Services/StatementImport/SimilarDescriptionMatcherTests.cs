using MyFinance.Application.Services.StatementImport;

namespace MyFinance.Application.Tests.Services.StatementImport;

public class SimilarDescriptionMatcherTests
{
    private readonly Guid _saude = Guid.NewGuid();
    private readonly Guid _lazer = Guid.NewGuid();

    private static SimilarityIndex Index(params (string Key, Guid CategoryId, double Weight)[] items) =>
        SimilarityIndex.Build(items);

    [Fact]
    public void Suggest_ToleraEspacoAMaisOuAMenosNoNomeDoComerciante()
    {
        var index = Index(("SMART FIT ACADEMIA", _saude, 5));

        var match = SimilarDescriptionMatcher.Suggest(index, "SMARTFIT ACADEMIA");

        Assert.NotNull(match);
        Assert.Equal(_saude, match.CategoryId);
        Assert.Equal("SMART FIT ACADEMIA", match.MatchedKey);
        Assert.True(match.Similarity >= SimilarDescriptionMatcher.MinBestSimilarity);
    }

    [Fact]
    public void Suggest_DescricaoSemRelacaoNaoGeraSugestao()
    {
        var index = Index(("SMART FIT ACADEMIA", _saude, 5));

        Assert.Null(SimilarDescriptionMatcher.Suggest(index, "LOJA DE SAPATOS"));
    }

    [Fact]
    public void Suggest_VizinhosQueDiscordamNaoGeramSugestao()
    {
        // Duas descrições igualmente próximas, em categorias diferentes: chutar uma
        // seria cara ou coroa.
        var index = Index(("LOJA CENTRAL A", _saude, 1), ("LOJA CENTRAL B", _lazer, 1));

        Assert.Null(SimilarDescriptionMatcher.Suggest(index, "LOJA CENTRAL C"));
    }

    [Fact]
    public void Suggest_VenceACategoriaComMaioriaDosVizinhos()
    {
        var index = Index(
            ("ACADEMIA BODY TECH SUL", _saude, 1),
            ("ACADEMIA BODY TECH NORTE", _saude, 1),
            ("ACADEMIA BODY TECH LESTE", _saude, 1),
            ("ACADEMIA BODY TECH OESTE", _lazer, 1));

        var match = SimilarDescriptionMatcher.Suggest(index, "ACADEMIA BODY TECH CENTRO");

        Assert.Equal(_saude, match?.CategoryId);
    }

    [Fact]
    public void Suggest_SemHistoricoNaoSugereNada()
    {
        Assert.Null(SimilarDescriptionMatcher.Suggest(SimilarityIndex.Empty, "QUALQUER COISA"));
    }

    [Fact]
    public void Nearest_DevolveOsMaisParecidosPrimeiroELimitaAK()
    {
        var index = Index(
            ("ACADEMIA BODY TECH", _saude, 1),
            ("ACADEMIA BODY TECH SUL", _saude, 1),
            ("MERCADO CENTRAL", _lazer, 1));

        var neighbors = index.Nearest("ACADEMIA BODY TECH CENTRO", k: 1, minSimilarity: 0.5);

        var best = Assert.Single(neighbors);
        Assert.Equal("ACADEMIA BODY TECH", best.DescriptionKey);
    }

    [Fact]
    public void Nearest_IgnoraEntradasAbaixoDaSimilaridadeMinima()
    {
        var index = Index(("MERCADO CENTRAL", _lazer, 1));

        Assert.Empty(index.Nearest("ACADEMIA BODY TECH", k: 5, minSimilarity: 0.5));
    }

    [Fact]
    public void Build_SomaOPesoDeEntradasComAMesmaDescricaoECategoria()
    {
        var index = Index(("SMART FIT ACADEMIA", _saude, 2), ("SMART FIT ACADEMIA", _saude, 3));

        Assert.Equal(1, index.Count);
        Assert.Equal(5, index.Nearest("SMART FIT ACADEMIA", 1, 0.5).Single().Weight);
    }
}
