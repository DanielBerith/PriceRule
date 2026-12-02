using System.Net;
using PriceRule.Application.Catalogue;
using PriceRule.IntegrationTests.Infrastructure;
using static PriceRule.IntegrationTests.Infrastructure.TestApi;

namespace PriceRule.IntegrationTests;

public class CatalogueApiTests(ApiFactory factory) : IClassFixture<ApiFactory>
{
    private readonly TestApi _api = factory.Api();

    [Fact]
    public async Task A_category_is_created_renamed_and_counts_its_products()
    {
        var category = await _api.CreateCategoryAsync();
        await _api.CreateProductAsync(categoryId: category.Id);
        await _api.CreateProductAsync(categoryId: category.Id);

        var renamed = await (await _api.Client.PutJsonAsync($"/api/categories/{category.Id}", new RenameCategoryRequest("Hand tools"))).ReadAsync<CategoryDto>();

        Assert.Equal(("Hand tools", 2), (renamed.Name, renamed.ProductCount));
        Assert.Equal(category.Code, renamed.Code);
    }

    [Fact]
    public async Task A_category_code_is_unique()
    {
        var category = await _api.CreateCategoryAsync();

        var response = await _api.Client.PostJsonAsync("/api/categories", new CreateCategoryRequest(category.Code.ToLowerInvariant(), "Again"));

        var problem = await response.ProblemAsync(HttpStatusCode.Conflict);
        Assert.Equal($"Category code {category.Code} is already in use.", problem.GetProperty("detail").GetString());
    }

    [Fact]
    public async Task Categories_are_searched_by_code_or_name()
    {
        var category = await _api.CreateCategoryAsync();

        var found = await _api.ListAsync<CategoryDto>($"/api/categories?search={category.Code[3..]}");

        Assert.Equal([category.Id], found.Items.Select(c => c.Id));
    }

    [Fact]
    public async Task A_product_is_created_with_its_category_code()
    {
        var category = await _api.CreateCategoryAsync();

        var response = await _api.Client.PostJsonAsync("/api/products", new CreateProductRequest("tl-hammer-x1", "Claw hammer", category.Id, 24m));

        var product = await response.ReadAsync<ProductDto>(HttpStatusCode.Created);
        Assert.Equal(("TL-HAMMER-X1", category.Code, 24m, true), (product.Sku, product.CategoryCode, product.BasePrice, product.IsActive));
        Assert.Equal($"/api/products/{product.Id}", response.Headers.Location?.ToString());
    }

    [Fact]
    public async Task A_sku_is_unique()
    {
        var product = await _api.CreateProductAsync();

        var response = await _api.Client.PostJsonAsync("/api/products", new CreateProductRequest(product.Sku, "Again", product.CategoryId, 5m));

        await response.ProblemAsync(HttpStatusCode.Conflict);
    }

    [Fact]
    public async Task A_product_needs_an_existing_category()
    {
        var response = await _api.Client.PostJsonAsync("/api/products", new CreateProductRequest(UniqueCode("SKU"), "Product", 99999, 5m));

        var problem = await response.ProblemAsync(HttpStatusCode.NotFound);
        Assert.Equal("Category 99999 was not found.", problem.GetProperty("detail").GetString());
    }

    [Fact]
    public async Task A_product_moves_category_and_changes_its_base_price()
    {
        var product = await _api.CreateProductAsync(24m);
        var other = await _api.CreateCategoryAsync();

        var updated = await (await _api.Client.PutJsonAsync($"/api/products/{product.Id}", new UpdateProductRequest("Claw hammer", other.Id, 25.5m))).ReadAsync<ProductDto>();

        Assert.Equal((other.Id, other.Code, 25.5m), (updated.CategoryId, updated.CategoryCode, updated.BasePrice));
    }

    [Fact]
    public async Task Deactivating_twice_is_a_broken_rule()
    {
        var product = await _api.CreateProductAsync();

        var deactivated = await (await _api.Client.PostAsync($"/api/products/{product.Id}/deactivate", null)).ReadAsync<ProductDto>();
        var again = await _api.Client.PostAsync($"/api/products/{product.Id}/deactivate", null);

        Assert.False(deactivated.IsActive);
        Assert.Equal("product_already_inactive", (await again.ProblemAsync(HttpStatusCode.UnprocessableEntity)).Code());
        Assert.True((await (await _api.Client.PostAsync($"/api/products/{product.Id}/activate", null)).ReadAsync<ProductDto>()).IsActive);
    }

    [Fact]
    public async Task Products_are_filtered_by_category_and_activity()
    {
        var category = await _api.CreateCategoryAsync();
        var active = await _api.CreateProductAsync(categoryId: category.Id);
        var inactive = await _api.CreateProductAsync(categoryId: category.Id);
        await _api.Client.PostAsync($"/api/products/{inactive.Id}/deactivate", null);

        var all = await _api.ListAsync<ProductDto>($"/api/products?categoryId={category.Id}");
        var onlyActive = await _api.ListAsync<ProductDto>($"/api/products?categoryId={category.Id}&isActive=true");

        Assert.Equal(2, all.TotalCount);
        Assert.Equal([active.Id], onlyActive.Items.Select(p => p.Id));
    }

    [Fact]
    public async Task Products_are_paged_in_sku_order()
    {
        var category = await _api.CreateCategoryAsync();
        for (var i = 0; i < 5; i++)
        {
            await _api.CreateProductAsync(categoryId: category.Id);
        }

        var page = await _api.ListAsync<ProductDto>($"/api/products?categoryId={category.Id}&page=2&pageSize=2");

        Assert.Equal((5, 3, 2), (page.TotalCount, page.TotalPages, page.Items.Count));
        Assert.True(page.HasPreviousPage && page.HasNextPage);
        Assert.True(string.CompareOrdinal(page.Items[0].Sku, page.Items[1].Sku) < 0);
    }

    [Fact]
    public async Task An_unknown_product_is_not_found() =>
        await (await _api.Client.GetAsync("/api/products/99999")).ProblemAsync(HttpStatusCode.NotFound);
}
