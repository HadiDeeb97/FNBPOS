using UniPos.Core;
using UniPos.Core.Entities;
using UniPos.Core.Menu;
using UniPos.Data;
using UniPos.Data.Services;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace UniPos.Tests;

public class CategoryColorTests
{
    [Fact]
    public void Every_colour_to_pick_from_is_different_and_carries_white_text()
    {
        Assert.Equal(CategoryColors.Palette.Count, CategoryColors.Palette.Distinct().Count());
        Assert.All(CategoryColors.Palette, c => Assert.Equal(c, CategoryColors.Normalize(c)));
        Assert.All(CategoryColors.Palette, c => Assert.True(CategoryColors.NeedsWhiteText(c), c));
        Assert.False(CategoryColors.NeedsWhiteText("#FDE68A"));
    }

    [Theory]
    [InlineData("#0f766e", "#0F766E")]
    [InlineData("  #0F766E ", "#0F766E")]
    [InlineData("0F766E", null)]
    [InlineData("#0F76", null)]
    [InlineData("#GGGGGG", null)]
    [InlineData("", null)]
    [InlineData(null, null)]
    public void Only_colours_written_as_hex_are_kept(string? typed, string? kept) => Assert.Equal(kept, CategoryColors.Normalize(typed));

    [Fact]
    public void A_category_without_a_colour_always_gets_the_same_one()
    {
        Assert.Equal("#123456", CategoryColors.For("#123456", 5));
        Assert.Equal(CategoryColors.For(null, 5), CategoryColors.For("rubbish", 5));
        Assert.NotEqual(CategoryColors.For(null, 5), CategoryColors.For(null, 6));
        Assert.Contains(CategoryColors.For(null, int.MaxValue), CategoryColors.Palette);
        Assert.Contains(CategoryColors.For(null, -1), CategoryColors.Palette);
    }

    [Fact]
    public async Task A_colour_is_saved_changed_and_taken_off()
    {
        await using var db = await TestDatabase.CreateAsync();
        var saved = await db.Categories.SaveAsync(new Category { Name = "Crepes", Color = "#be123c" });
        Assert.Equal("#BE123C", (await db.Categories.GetAllAsync()).Single(c => c.Id == saved.Id).Color);

        await db.Categories.SaveAsync(new Category { Id = saved.Id, Name = "Crepes", Color = "not a colour" });
        Assert.Null((await db.Categories.GetAllAsync()).Single(c => c.Id == saved.Id).Color);
    }
}

public class ProductPhotoTests
{
    private static ProductPhotoService Photos(TestDatabase db) => new(db.Factory);

    [Fact]
    public async Task A_photo_is_set_replaced_and_removed()
    {
        await using var db = await TestDatabase.CreateAsync();
        var photos = Photos(db);
        var items = (await db.CreateTeeAsync()).Items;
        Assert.Empty(await photos.GetVersionsAsync());

        await photos.SetAsync(items[0].Id, [1, 2, 3], db.Manager.Id);
        var first = await photos.GetVersionsAsync();
        Assert.Equal([items[0].Id], first.Keys);

        await Task.Delay(20);
        await photos.SetAsync(items[0].Id, [4, 5], db.Admin.Id);
        Assert.Equal(new byte[] { 4, 5 }, (await photos.GetAsync(items.Select(i => i.Id))).Single().Image);
        Assert.NotEqual(first[items[0].Id], (await photos.GetVersionsAsync())[items[0].Id]); // other tills see that it changed

        await photos.SetAsync(items[0].Id, null, db.Admin.Id);
        await photos.SetAsync(items[0].Id, null, db.Admin.Id); // nothing left to remove
        Assert.Empty(await photos.GetVersionsAsync());
        Assert.Empty(await photos.GetAsync([]));
    }

    [Fact]
    public async Task A_photo_is_refused_without_permission_when_too_large_or_for_no_item()
    {
        await using var db = await TestDatabase.CreateAsync();
        var photos = Photos(db);
        var item = (await db.CreateTeeAsync()).Items[0];
        await Assert.ThrowsAsync<BusinessRuleException>(() => photos.SetAsync(item.Id, [1], db.Cashier.Id));
        await Assert.ThrowsAsync<BusinessRuleException>(() => photos.SetAsync(item.Id, new byte[ProductPhotoLimits.MaxBytes + 1], db.Admin.Id));
        await Assert.ThrowsAsync<BusinessRuleException>(() => photos.SetAsync(999_999, [1], db.Admin.Id));
        Assert.Empty(await photos.GetVersionsAsync());
    }

    [Fact]
    public async Task Saving_an_item_keeps_its_photo_and_deleting_it_deletes_the_photo()
    {
        await using var db = await TestDatabase.CreateAsync();
        var photos = Photos(db);
        var category = await db.Categories.SaveAsync(new Category { Name = "Crepes" });
        var item = await db.Products.SaveAsync(new Product { Name = "Nutella", CategoryId = category.Id, Price = 5 }, db.Admin.Id);
        await photos.SetAsync(item.Id, [1, 2, 3], db.Admin.Id);

        item.Price = 6;
        await db.Products.SaveAsync(item, db.Admin.Id);
        Assert.Single(await photos.GetVersionsAsync());

        Assert.True(await db.Products.DeleteAsync(item.Id));
        Assert.Empty(await photos.GetVersionsAsync());
    }

    [Fact]
    public async Task A_menu_from_the_version_before_keeps_everything_when_upgraded()
    {
        await using var db = await TestDatabase.CreateAsync();
        var item = (await db.CreateTeeAsync()).Items[0];
        await using var ctx = await db.Factory.CreateDbContextAsync();
        var migrator = ctx.GetService<IMigrator>();
        await migrator.MigrateAsync("PriceCurrency");
        await migrator.MigrateAsync();

        Assert.Equal(item.Name, (await db.Products.GetAsync(item.Id))!.Name);
        Assert.All(await db.Categories.GetAllAsync(), c => Assert.Null(c.Color));
        Assert.Empty(await Photos(db).GetVersionsAsync());
    }
}
