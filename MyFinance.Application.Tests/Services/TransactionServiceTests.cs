using Moq;
using MyFinance.Application.Dtos;
using MyFinance.Application.Dtos.StatementImport;
using MyFinance.Application.Interfaces.Repositories;
using MyFinance.Application.Services;
using MyFinance.Application.Tests.TestHelpers;
using MyFinance.Domain.Entities;
using MyFinance.Domain.Enums;

namespace MyFinance.Application.Tests.Services;

public class TransactionServiceTests
{
    private readonly Mock<ITransactionRepository> _transactionRepository = new();
    private readonly Mock<IAccountRepository> _accountRepository = new();
    private readonly Mock<ICategoryRepository> _categoryRepository = new();
    private readonly Mock<IFinancialGoalRepository> _goalRepository = new();
    private readonly Mock<ICategoryRuleRepository> _categoryRuleRepository = new();
    private readonly TransactionService _sut;
    private readonly Guid _userId = Guid.NewGuid();

    public TransactionServiceTests()
    {
        _sut = new TransactionService(
            _transactionRepository.Object,
            _accountRepository.Object,
            _categoryRepository.Object,
            _goalRepository.Object,
            _categoryRuleRepository.Object);
        _transactionRepository.Setup(r => r.BeginTransactionAsync()).ReturnsAsync(MockDbTransaction.Create().Object);
        _categoryRepository.Setup(r => r.GetAllByUserIdAsync(_userId)).ReturnsAsync(Array.Empty<Category>());
    }

    private Account BuildAccount(decimal initial = 1000m) => new("Conta", AccountType.ContaCorrente, initial, _userId);
    private Category BuildCategory() => new("Categoria", _userId);

    /// <summary>
    /// Declara quais categorias existem para o usuário. O lote valida o CategoryId
    /// contra essa lista, então um teste que usa um Id solto é rejeitado — como
    /// seria em produção.
    /// </summary>
    private void ComCategorias(params Category[] categorias) =>
        _categoryRepository.Setup(r => r.GetAllByUserIdAsync(_userId)).ReturnsAsync(categorias);

    // ---------- CreateTransactionAsync ----------

    [Fact]
    public async Task CreateTransactionAsync_Expense_DebitsAccountAndPersists()
    {
        var account = BuildAccount(1000m);
        var category = BuildCategory();
        var dto = new CreateTransactionRequestDto
        {
            Description = "Almoço",
            Amount = 50m,
            Type = TransactionType.Expense,
            Date = DateTime.UtcNow,
            AccountId = account.Id,
            CategoryId = category.Id
        };

        _accountRepository.Setup(r => r.GetByIdAsync(account.Id, _userId)).ReturnsAsync(account);
        _categoryRepository.Setup(r => r.GetByIdAsync(category.Id, _userId)).ReturnsAsync(category);
        _transactionRepository.Setup(r => r.GetByIdAsync(It.IsAny<Guid>(), _userId))
            .ReturnsAsync(new Transaction("Almoço", -50m, TransactionType.Expense, dto.Date, account.Id, category.Id));

        var result = await _sut.CreateTransactionAsync(dto, _userId);

        Assert.True(result.Success);
        Assert.NotNull(result.Data);
        Assert.Equal(950m, account.Balance); // 1000 - 50
        _transactionRepository.Verify(r => r.AddAsync(It.Is<Transaction>(t => t.Amount == -50m)), Times.Once);
        _transactionRepository.Verify(r => r.SaveChangesAsync(), Times.Once);
    }

    [Fact]
    public async Task CreateTransactionAsync_Income_CreditsAccount()
    {
        var account = BuildAccount(1000m);
        var category = BuildCategory();
        var dto = new CreateTransactionRequestDto
        {
            Description = "Salário",
            Amount = 500m,
            Type = TransactionType.Income,
            Date = DateTime.UtcNow,
            AccountId = account.Id,
            CategoryId = category.Id
        };

        _accountRepository.Setup(r => r.GetByIdAsync(account.Id, _userId)).ReturnsAsync(account);
        _categoryRepository.Setup(r => r.GetByIdAsync(category.Id, _userId)).ReturnsAsync(category);
        _transactionRepository.Setup(r => r.GetByIdAsync(It.IsAny<Guid>(), _userId))
            .ReturnsAsync(new Transaction("Salário", 500m, TransactionType.Income, dto.Date, account.Id, category.Id));

        var result = await _sut.CreateTransactionAsync(dto, _userId);

        Assert.True(result.Success);
        Assert.Equal(1500m, account.Balance);
        _transactionRepository.Verify(r => r.AddAsync(It.Is<Transaction>(t => t.Amount == 500m)), Times.Once);
    }

    [Fact]
    public async Task CreateTransactionAsync_WhenAccountNotFound_ReturnsFailure()
    {
        _accountRepository.Setup(r => r.GetByIdAsync(It.IsAny<Guid>(), It.IsAny<Guid>())).ReturnsAsync((Account?)null);
        var dto = new CreateTransactionRequestDto { AccountId = Guid.NewGuid(), CategoryId = Guid.NewGuid(), Amount = 10m };

        var result = await _sut.CreateTransactionAsync(dto, _userId);

        Assert.False(result.Success);
        _transactionRepository.Verify(r => r.AddAsync(It.IsAny<Transaction>()), Times.Never);
    }

    [Fact]
    public async Task CreateTransactionAsync_WhenCategoryNotFound_ReturnsFailure()
    {
        var account = BuildAccount();
        _accountRepository.Setup(r => r.GetByIdAsync(account.Id, _userId)).ReturnsAsync(account);
        _categoryRepository.Setup(r => r.GetByIdAsync(It.IsAny<Guid>(), It.IsAny<Guid>())).ReturnsAsync((Category?)null);
        var dto = new CreateTransactionRequestDto { AccountId = account.Id, CategoryId = Guid.NewGuid(), Amount = 10m };

        var result = await _sut.CreateTransactionAsync(dto, _userId);

        Assert.False(result.Success);
        _transactionRepository.Verify(r => r.AddAsync(It.IsAny<Transaction>()), Times.Never);
    }

    [Fact]
    public async Task CreateTransactionAsync_InvestmentWithGoal_AddsContributionToGoal()
    {
        var account = BuildAccount(1000m);
        var category = BuildCategory();
        var goal = new FinancialGoal(_userId, "Meta", 5000m, DateTime.UtcNow);
        var dto = new CreateTransactionRequestDto
        {
            Description = "Aporte",
            Amount = 200m,
            Type = TransactionType.Investment,
            Date = DateTime.UtcNow,
            AccountId = account.Id,
            CategoryId = category.Id,
            FinancialGoalId = goal.Id
        };

        _accountRepository.Setup(r => r.GetByIdAsync(account.Id, _userId)).ReturnsAsync(account);
        _categoryRepository.Setup(r => r.GetByIdAsync(category.Id, _userId)).ReturnsAsync(category);
        _goalRepository.Setup(r => r.GetByIdAsync(goal.Id)).ReturnsAsync(goal);
        _transactionRepository.Setup(r => r.GetByIdAsync(It.IsAny<Guid>(), _userId))
            .ReturnsAsync(new Transaction("Aporte", -200m, TransactionType.Investment, dto.Date, account.Id, category.Id, goal.Id));

        var result = await _sut.CreateTransactionAsync(dto, _userId);

        Assert.True(result.Success);
        Assert.Equal(800m, account.Balance);      // débito de 200
        Assert.Equal(200m, goal.CurrentAmount);   // aporte creditado na meta
        _goalRepository.Verify(r => r.UpdateAsync(goal), Times.Once);
    }

    [Fact]
    public async Task CreateTransactionAsync_InvestmentWithMissingGoal_ReturnsFailure()
    {
        var account = BuildAccount();
        var category = BuildCategory();
        var dto = new CreateTransactionRequestDto
        {
            Description = "Aporte",
            Amount = 200m,
            Type = TransactionType.Investment,
            Date = DateTime.UtcNow,
            AccountId = account.Id,
            CategoryId = category.Id,
            FinancialGoalId = Guid.NewGuid()
        };

        _accountRepository.Setup(r => r.GetByIdAsync(account.Id, _userId)).ReturnsAsync(account);
        _categoryRepository.Setup(r => r.GetByIdAsync(category.Id, _userId)).ReturnsAsync(category);
        _goalRepository.Setup(r => r.GetByIdAsync(It.IsAny<Guid>())).ReturnsAsync((FinancialGoal)null!);

        var result = await _sut.CreateTransactionAsync(dto, _userId);

        Assert.False(result.Success);
        _transactionRepository.Verify(r => r.SaveChangesAsync(), Times.Never);
    }

    // ---------- GetTransactionByIdAsync ----------

    [Fact]
    public async Task GetTransactionByIdAsync_WhenFound_ReturnsDto()
    {
        var account = BuildAccount();
        var category = BuildCategory();
        var transaction = new Transaction("Compra", -30m, TransactionType.Expense, DateTime.UtcNow, account.Id, category.Id);
        _transactionRepository.Setup(r => r.GetByIdAsync(transaction.Id, _userId)).ReturnsAsync(transaction);

        var result = await _sut.GetTransactionByIdAsync(transaction.Id, _userId);

        Assert.True(result.Success);
        Assert.Equal(transaction.Id, result.Data!.Id);
        Assert.Equal(-30m, result.Data.Amount);
    }

    [Fact]
    public async Task GetTransactionByIdAsync_WhenNotFound_ReturnsFailure()
    {
        _transactionRepository.Setup(r => r.GetByIdAsync(It.IsAny<Guid>(), It.IsAny<Guid>())).ReturnsAsync((Transaction?)null);

        var result = await _sut.GetTransactionByIdAsync(Guid.NewGuid(), _userId);

        Assert.False(result.Success);
        Assert.Null(result.Data);
    }

    // ---------- GetTransactionsByAccountIdAsync ----------

    [Fact]
    public async Task GetTransactionsByAccountIdAsync_ReturnsMappedList()
    {
        var accountId = Guid.NewGuid();
        var catId = Guid.NewGuid();
        var transactions = new List<Transaction>
        {
            new("A", -10m, TransactionType.Expense, DateTime.UtcNow, accountId, catId),
            new("B", 20m, TransactionType.Income, DateTime.UtcNow, accountId, catId)
        };
        _transactionRepository.Setup(r => r.GetAllByAccountIdAsync(accountId, _userId)).ReturnsAsync(transactions);

        var result = await _sut.GetTransactionsByAccountIdAsync(accountId, _userId);

        Assert.True(result.Success);
        Assert.Equal(2, result.Data!.Count());
    }

    // ---------- UpdateTransactionAsync ----------

    [Fact]
    public async Task UpdateTransactionAsync_SameAccount_AdjustsBalanceAndReassigns()
    {
        var account = BuildAccount(1000m);
        var category = BuildCategory();
        // transação existente: despesa de -100 (saldo já reflete isso conceitualmente)
        var existing = new Transaction("Antiga", -100m, TransactionType.Expense, DateTime.UtcNow, account.Id, category.Id);

        _transactionRepository.Setup(r => r.GetByIdAsync(existing.Id, _userId)).ReturnsAsync(existing);
        _accountRepository.Setup(r => r.GetByIdAsync(account.Id, _userId)).ReturnsAsync(account);

        var dto = new UpdateTransactionRequestDto
        {
            Description = "Atualizada",
            Amount = 40m,
            Type = TransactionType.Income, // vira receita +40
            Date = DateTime.UtcNow,
            AccountId = account.Id,
            CategoryId = category.Id
        };

        var result = await _sut.UpdateTransactionAsync(existing.Id, dto, _userId);

        Assert.True(result.Success);
        // reverte -(-100)=+100 e aplica +40  => 1000 + 100 + 40 = 1140
        Assert.Equal(1140m, account.Balance);
        Assert.Equal("Atualizada", existing.Description);
        Assert.Equal(40m, existing.Amount);
        Assert.Equal(TransactionType.Income, existing.Type);
        _transactionRepository.Verify(r => r.Update(existing), Times.Once);
    }

    [Fact]
    public async Task UpdateTransactionAsync_TrocarACategoriaEnsinaARegraParaAProximaImportacao()
    {
        var account = BuildAccount(1000m);
        var antiga = BuildCategory();
        var nova = new Category("Transporte", _userId);
        var existing = new Transaction("DL*UberRides", -20m, TransactionType.Expense, DateTime.UtcNow, account.Id, antiga.Id);

        _transactionRepository.Setup(r => r.GetByIdAsync(existing.Id, _userId)).ReturnsAsync(existing);
        _accountRepository.Setup(r => r.GetByIdAsync(account.Id, _userId)).ReturnsAsync(account);
        _categoryRepository.Setup(r => r.GetByIdAsync(nova.Id, _userId)).ReturnsAsync(nova);

        var dto = new UpdateTransactionRequestDto
        {
            Description = "DL*UberRides",
            Amount = 20m,
            Type = TransactionType.Expense,
            Date = DateTime.UtcNow,
            AccountId = account.Id,
            CategoryId = nova.Id
        };

        var result = await _sut.UpdateTransactionAsync(existing.Id, dto, _userId);

        Assert.True(result.Success);
        _categoryRuleRepository.Verify(r => r.UpsertRangeAsync(
            _userId,
            It.Is<IReadOnlyCollection<CategoryRuleDraft>>(drafts =>
                drafts.Single().DescriptionKey == "DL UBERRIDES"
                && drafts.Single().CategoryId == nova.Id)),
            Times.Once);
    }

    [Fact]
    public async Task UpdateTransactionAsync_SemTrocarACategoriaNaoMexeNasRegras()
    {
        var account = BuildAccount(1000m);
        var category = BuildCategory();
        var existing = new Transaction("Antiga", -100m, TransactionType.Expense, DateTime.UtcNow, account.Id, category.Id);

        _transactionRepository.Setup(r => r.GetByIdAsync(existing.Id, _userId)).ReturnsAsync(existing);
        _accountRepository.Setup(r => r.GetByIdAsync(account.Id, _userId)).ReturnsAsync(account);

        var dto = new UpdateTransactionRequestDto
        {
            Description = "Só o valor mudou",
            Amount = 90m,
            Type = TransactionType.Expense,
            Date = DateTime.UtcNow,
            AccountId = account.Id,
            CategoryId = category.Id
        };

        await _sut.UpdateTransactionAsync(existing.Id, dto, _userId);

        _categoryRuleRepository.Verify(r => r.UpsertRangeAsync(
            It.IsAny<Guid>(), It.IsAny<IReadOnlyCollection<CategoryRuleDraft>>()), Times.Never);
    }

    [Fact]
    public async Task UpdateTransactionAsync_WhenTransactionNotFound_ReturnsFailure()
    {
        _transactionRepository.Setup(r => r.GetByIdAsync(It.IsAny<Guid>(), It.IsAny<Guid>())).ReturnsAsync((Transaction?)null);
        var dto = new UpdateTransactionRequestDto { AccountId = Guid.NewGuid(), CategoryId = Guid.NewGuid(), Amount = 10m };

        var result = await _sut.UpdateTransactionAsync(Guid.NewGuid(), dto, _userId);

        Assert.False(result.Success);
        _transactionRepository.Verify(r => r.Update(It.IsAny<Transaction>()), Times.Never);
    }

    [Fact]
    public async Task UpdateTransactionAsync_WhenOriginalAccountNotFound_ReturnsFailure()
    {
        var category = BuildCategory();
        var accountId = Guid.NewGuid();
        var existing = new Transaction("Antiga", -100m, TransactionType.Expense, DateTime.UtcNow, accountId, category.Id);
        _transactionRepository.Setup(r => r.GetByIdAsync(existing.Id, _userId)).ReturnsAsync(existing);
        _accountRepository.Setup(r => r.GetByIdAsync(accountId, _userId)).ReturnsAsync((Account?)null);

        var dto = new UpdateTransactionRequestDto { AccountId = accountId, CategoryId = category.Id, Amount = 10m, Type = TransactionType.Expense, Date = DateTime.UtcNow, Description = "X" };

        var result = await _sut.UpdateTransactionAsync(existing.Id, dto, _userId);

        Assert.False(result.Success);
    }

    // ---------- DeleteTransactionAsync ----------

    [Fact]
    public async Task DeleteTransactionAsync_WhenFound_ReversesBalanceAndDeletes()
    {
        var account = BuildAccount(1000m);
        var category = BuildCategory();
        var transaction = new Transaction("Despesa", -100m, TransactionType.Expense, DateTime.UtcNow, account.Id, category.Id);

        _transactionRepository.Setup(r => r.GetByIdAsync(transaction.Id, _userId)).ReturnsAsync(transaction);
        _accountRepository.Setup(r => r.GetByIdAsync(account.Id, _userId)).ReturnsAsync(account);

        var result = await _sut.DeleteTransactionAsync(transaction.Id, _userId);

        Assert.True(result.Success);
        Assert.True(result.Data);
        Assert.Equal(1100m, account.Balance); // reverte o débito de -100
        _transactionRepository.Verify(r => r.Delete(transaction), Times.Once);
        _transactionRepository.Verify(r => r.SaveChangesAsync(), Times.Once);
    }

    [Fact]
    public async Task DeleteTransactionAsync_WhenNotFound_ReturnsFailure()
    {
        _transactionRepository.Setup(r => r.GetByIdAsync(It.IsAny<Guid>(), It.IsAny<Guid>())).ReturnsAsync((Transaction?)null);

        var result = await _sut.DeleteTransactionAsync(Guid.NewGuid(), _userId);

        Assert.False(result.Success);
        _transactionRepository.Verify(r => r.Delete(It.IsAny<Transaction>()), Times.Never);
    }

    // ---------- SearchTransactionsAsync ----------

    [Fact]
    public async Task SearchTransactionsAsync_ReturnsFilteredResults()
    {
        var accountId = Guid.NewGuid();
        var catId = Guid.NewGuid();
        var filters = new TransactionSearchRequestDto();
        var transactions = new List<Transaction>
        {
            new("Filtrada", -10m, TransactionType.Expense, DateTime.UtcNow, accountId, catId)
        };
        _transactionRepository.Setup(r => r.GetByFilterAsync(_userId, filters)).ReturnsAsync(transactions);

        var result = await _sut.SearchTransactionsAsync(_userId, filters);

        Assert.True(result.Success);
        Assert.Single(result.Data!);
    }

    // ---------- SaveBatchAsync ----------

    [Fact]
    public async Task SaveBatchAsync_WithExistingCategory_UpdatesAccountBalanceAndAddsRange()
    {
        var account = BuildAccount(1000m);
        var category = BuildCategory();
        ComCategorias(category);
        var dtos = new List<SaveBatchTransactionRequestDto>
        {
            new() { Description = "T1", Amount = -50m, Date = DateTime.UtcNow, AccountId = account.Id, CategoryId = category.Id, IsNewCategory = false },
            new() { Description = "T2", Amount = 200m, Date = DateTime.UtcNow, AccountId = account.Id, CategoryId = category.Id, IsNewCategory = false }
        };

        _accountRepository.Setup(r => r.GetByIdAsync(account.Id, _userId)).ReturnsAsync(account);

        await _sut.SaveBatchAsync(dtos, _userId);

        Assert.Equal(1150m, account.Balance); // 1000 - 50 + 200
        _transactionRepository.Verify(r => r.AddRangeAsync(It.Is<IEnumerable<Transaction>>(t => t.Count() == 2)), Times.Once);
        _transactionRepository.Verify(r => r.SaveChangesAsync(), Times.Once);
    }

    [Fact]
    public async Task SaveBatchAsync_WithNewCategory_CreatesCategoryOnce()
    {
        var account = BuildAccount(1000m);
        var dtos = new List<SaveBatchTransactionRequestDto>
        {
            new() { Description = "T1", Amount = -50m, Date = DateTime.UtcNow, AccountId = account.Id, IsNewCategory = true, NewCategoryName = "Mercado" },
            new() { Description = "T2", Amount = -20m, Date = DateTime.UtcNow, AccountId = account.Id, IsNewCategory = true, NewCategoryName = "Mercado" }
        };

        _accountRepository.Setup(r => r.GetByIdAsync(account.Id, _userId)).ReturnsAsync(account);
        _categoryRepository.Setup(r => r.GetByNameAsync("Mercado", _userId)).ReturnsAsync((Category?)null);

        await _sut.SaveBatchAsync(dtos, _userId);

        // Mesma categoria nova reutilizada entre as duas transações -> criada só uma vez
        _categoryRepository.Verify(r => r.AddAsync(It.IsAny<Category>()), Times.Once);
        _transactionRepository.Verify(r => r.AddRangeAsync(It.Is<IEnumerable<Transaction>>(t => t.Count() == 2)), Times.Once);
    }

    [Fact]
    public async Task SaveBatchAsync_AprendeADescricaoNormalizadaComACategoriaEscolhida()
    {
        // O que o usuário confirma aqui é o que vai categorizar a próxima
        // importação — inclusive com o agente de IA fora do ar.
        var account = BuildAccount(1000m);
        var category = BuildCategory();
        ComCategorias(category);
        var dtos = new List<SaveBatchTransactionRequestDto>
        {
            new() { Description = "IFD*IFOOD CLUB   Osasco   BRA", Amount = -5.95m, Date = DateTime.UtcNow, AccountId = account.Id, CategoryId = category.Id, IsNewCategory = false }
        };

        _accountRepository.Setup(r => r.GetByIdAsync(account.Id, _userId)).ReturnsAsync(account);

        await _sut.SaveBatchAsync(dtos, _userId);

        _categoryRuleRepository.Verify(r => r.UpsertRangeAsync(
            _userId,
            It.Is<IReadOnlyCollection<CategoryRuleDraft>>(drafts =>
                drafts.Count == 1
                && drafts.Single().DescriptionKey == "IFD IFOOD CLUB OSASCO"
                && drafts.Single().CategoryId == category.Id)),
            Times.Once);
    }

    [Fact]
    public async Task SaveBatchAsync_AprendeUmaRegraPorDescricaoAindaQueRepetidaNoLote()
    {
        var account = BuildAccount(1000m);
        var category = BuildCategory();
        ComCategorias(category);
        var dtos = new List<SaveBatchTransactionRequestDto>
        {
            new() { Description = "DL*UberRides", Amount = -9.94m, Date = DateTime.UtcNow, AccountId = account.Id, CategoryId = category.Id },
            new() { Description = "DL*UberRides", Amount = -8.94m, Date = DateTime.UtcNow, AccountId = account.Id, CategoryId = category.Id }
        };

        _accountRepository.Setup(r => r.GetByIdAsync(account.Id, _userId)).ReturnsAsync(account);

        await _sut.SaveBatchAsync(dtos, _userId);

        _categoryRuleRepository.Verify(r => r.UpsertRangeAsync(
            _userId, It.Is<IReadOnlyCollection<CategoryRuleDraft>>(drafts => drafts.Count == 1)), Times.Once);
    }

    [Fact]
    public async Task SaveBatchAsync_AprendeTambemACategoriaCriadaNoMomento()
    {
        var account = BuildAccount(1000m);
        var dtos = new List<SaveBatchTransactionRequestDto>
        {
            new() { Description = "PADARIA CENTRAL", Amount = -12m, Date = DateTime.UtcNow, AccountId = account.Id, IsNewCategory = true, NewCategoryName = "Padaria" }
        };

        _accountRepository.Setup(r => r.GetByIdAsync(account.Id, _userId)).ReturnsAsync(account);
        _categoryRepository.Setup(r => r.GetByNameAsync("Padaria", _userId)).ReturnsAsync((Category?)null);

        await _sut.SaveBatchAsync(dtos, _userId);

        _categoryRuleRepository.Verify(r => r.UpsertRangeAsync(
            _userId,
            It.Is<IReadOnlyCollection<CategoryRuleDraft>>(drafts =>
                drafts.Single().DescriptionKey == "PADARIA CENTRAL"
                && drafts.Single().CategoryId != Guid.Empty)),
            Times.Once);
    }

    [Fact]
    public async Task SaveBatchAsync_ContaInexistente_DevolveErroDeValidacaoSemGravar()
    {
        _accountRepository.Setup(r => r.GetByIdAsync(It.IsAny<Guid>(), It.IsAny<Guid>())).ReturnsAsync((Account?)null);
        var dtos = new List<SaveBatchTransactionRequestDto>
        {
            new() { Description = "T1", Amount = -50m, Date = DateTime.UtcNow, AccountId = Guid.NewGuid(), CategoryId = Guid.NewGuid() }
        };

        var response = await _sut.SaveBatchAsync(dtos, _userId);

        Assert.False(response.Success);
        Assert.Contains("Conta não encontrada", Assert.Single(response.Data!.Errors).Message);
        _transactionRepository.Verify(r => r.AddRangeAsync(It.IsAny<IEnumerable<Transaction>>()), Times.Never);
    }

    [Fact]
    public async Task SaveBatchAsync_LoteValido_DevolveAContagemSalva()
    {
        var account = BuildAccount(1000m);
        var category = BuildCategory();
        ComCategorias(category);
        _accountRepository.Setup(r => r.GetByIdAsync(account.Id, _userId)).ReturnsAsync(account);

        var dtos = new List<SaveBatchTransactionRequestDto>
        {
            new() { Description = "T1", Amount = -50m, Date = DateTime.UtcNow, AccountId = account.Id, CategoryId = category.Id },
            new() { Description = "T2", Amount = -20m, Date = DateTime.UtcNow, AccountId = account.Id, CategoryId = category.Id }
        };

        var response = await _sut.SaveBatchAsync(dtos, _userId);

        Assert.True(response.Success);
        Assert.Equal(2, response.Data!.SavedCount);
        Assert.Empty(response.Data.Errors);
    }

    [Fact]
    public async Task SaveBatchAsync_LinhaSemCategoria_ApontaOIndiceENaoGravaNada()
    {
        var account = BuildAccount(1000m);
        var category = BuildCategory();
        ComCategorias(category);
        _accountRepository.Setup(r => r.GetByIdAsync(account.Id, _userId)).ReturnsAsync(account);

        var dtos = new List<SaveBatchTransactionRequestDto>
        {
            new() { Description = "T1", Amount = -50m, Date = DateTime.UtcNow, AccountId = account.Id, CategoryId = category.Id },
            new() { Description = "SEM CATEGORIA", Amount = -20m, Date = DateTime.UtcNow, AccountId = account.Id, CategoryId = null }
        };

        var response = await _sut.SaveBatchAsync(dtos, _userId);

        var erro = Assert.Single(response.Data!.Errors);
        Assert.Equal(1, erro.Index);
        Assert.Equal("SEM CATEGORIA", erro.Description);
        Assert.Equal(0, response.Data.SavedCount);

        // A linha válida do mesmo lote também não pode ter entrado: é tudo ou nada.
        _transactionRepository.Verify(r => r.AddRangeAsync(It.IsAny<IEnumerable<Transaction>>()), Times.Never);
    }

    [Fact]
    public async Task SaveBatchAsync_CategoriaDeOutroUsuario_EhRejeitadaNaValidacao()
    {
        // Antes, um Id destes só falhava no banco como violação de chave
        // estrangeira, virando mensagem cifrada na tela.
        var account = BuildAccount(1000m);
        ComCategorias(BuildCategory());
        _accountRepository.Setup(r => r.GetByIdAsync(account.Id, _userId)).ReturnsAsync(account);

        var dtos = new List<SaveBatchTransactionRequestDto>
        {
            new() { Description = "T1", Amount = -50m, Date = DateTime.UtcNow, AccountId = account.Id, CategoryId = Guid.NewGuid() }
        };

        var response = await _sut.SaveBatchAsync(dtos, _userId);

        Assert.False(response.Success);
        Assert.Contains("não existe mais", Assert.Single(response.Data!.Errors).Message);
        _transactionRepository.Verify(r => r.AddRangeAsync(It.IsAny<IEnumerable<Transaction>>()), Times.Never);
    }

    [Fact]
    public async Task SaveBatchAsync_NovaCategoriaSemNome_EhRejeitada()
    {
        var account = BuildAccount(1000m);
        ComCategorias(BuildCategory());
        _accountRepository.Setup(r => r.GetByIdAsync(account.Id, _userId)).ReturnsAsync(account);

        var dtos = new List<SaveBatchTransactionRequestDto>
        {
            new() { Description = "T1", Amount = -50m, Date = DateTime.UtcNow, AccountId = account.Id, IsNewCategory = true, NewCategoryName = "  " }
        };

        var response = await _sut.SaveBatchAsync(dtos, _userId);

        Assert.Contains("nova categoria", Assert.Single(response.Data!.Errors).Message);
    }

    [Fact]
    public async Task SaveBatchAsync_ComErro_NaoAlteraOSaldoDaConta()
    {
        var account = BuildAccount(1000m);
        ComCategorias(BuildCategory());
        _accountRepository.Setup(r => r.GetByIdAsync(account.Id, _userId)).ReturnsAsync(account);

        var dtos = new List<SaveBatchTransactionRequestDto>
        {
            new() { Description = "T1", Amount = -50m, Date = DateTime.UtcNow, AccountId = account.Id, CategoryId = Guid.NewGuid() }
        };

        await _sut.SaveBatchAsync(dtos, _userId);

        Assert.Equal(1000m, account.Balance);
    }

    [Fact]
    public async Task SaveBatchAsync_WithEmptyList_DoesNothing()
    {
        await _sut.SaveBatchAsync(new List<SaveBatchTransactionRequestDto>(), _userId);

        _transactionRepository.Verify(r => r.AddRangeAsync(It.IsAny<IEnumerable<Transaction>>()), Times.Never);
    }
}
