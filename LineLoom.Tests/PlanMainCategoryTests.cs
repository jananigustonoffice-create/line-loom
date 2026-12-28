using LineLoom.Domain;
using LineLoom.Services;
using Xunit;

namespace LineLoom.Tests;

public class PlanMainCategoryTests
{
    private static readonly PlanMainCategory Lookup = new(
        new[] { new PlanMainCategory.Book("PO1", "M1", "Tee", "Tops"), new PlanMainCategory.Book("PO2", "M2", "Jogger", "Bottoms") },
        new[] { new OrderBookMaster { Kind = ObMasterKind.Category, Name = "Polo", MainCategory = "Tops" }, new OrderBookMaster { Kind = ObMasterKind.MainCategory, Name = "Outerwear" } });

    [Theory]
    [InlineData("po1", "m1", "anything", "TOPS")]      // the order book line of the PO
    [InlineData(null, "M2", null, "BOTTOMS")]          // the model
    [InlineData(null, "X", "jogger", "BOTTOMS")]       // a take category of the order book
    [InlineData(null, "X", "Polo", "TOPS")]            // a take category of the master
    [InlineData(null, "X", "Outerwear", "OUTERWEAR")]  // the description is a main category already
    [InlineData(null, "X", "unknown", PlanMainCategory.None)]
    public void Finds_the_main_category(string? po, string model, string? description, string expected)
        => Assert.Equal(expected, Lookup.Of(new PlanRow { MiePo = po, Model = model, Description = description }));
}
