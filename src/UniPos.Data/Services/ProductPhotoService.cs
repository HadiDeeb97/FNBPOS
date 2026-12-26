using UniPos.Core;
using UniPos.Core.Entities;
using UniPos.Core.Localization;
using UniPos.Core.Security;
using Microsoft.EntityFrameworkCore;

namespace UniPos.Data.Services;

public static class ProductPhotoLimits
{
    /// <summary>The app makes photos of about 25 KB first, which is far below this.</summary>
    public const int MaxBytes = 512 * 1024;
}

/// <summary>The photos on the touch register's item cards, shared by every till.</summary>
public class ProductPhotoService(IDbContextFactory<PosDbContext> factory)
{
    /// <summary>Which items have a photo and when it last changed, so a till only loads the ones it doesn't have yet.</summary>
    public async Task<Dictionary<int, DateTime>> GetVersionsAsync(CancellationToken ct = default)
    {
        await using var db = await factory.CreateDbContextAsync(ct);
        return await db.ProductPhotos.AsNoTracking().ToDictionaryAsync(p => p.ProductId, p => p.UpdatedAt, ct);
    }

    public async Task<List<ProductPhoto>> GetAsync(IEnumerable<int> productIds, CancellationToken ct = default)
    {
        var ids = productIds.Distinct().ToList();
        if (ids.Count == 0) return [];
        await using var db = await factory.CreateDbContextAsync(ct);
        return await db.ProductPhotos.AsNoTracking().Where(p => ids.Contains(p.ProductId)).ToListAsync(ct);
    }

    /// <summary>Sets or replaces an item's photo; null or empty removes it. For those who may change the menu.</summary>
    public async Task SetAsync(int productId, byte[]? image, int userId, CancellationToken ct = default)
    {
        if (image is { Length: > ProductPhotoLimits.MaxBytes }) throw new BusinessRuleException(Loc.T("Err.PhotoTooLarge"));

        await using var db = await factory.CreateDbContextAsync(ct);
        var user = await db.Users.AsNoTracking().FirstOrDefaultAsync(u => u.Id == userId && u.IsActive, ct);
        if (user is null || !Permissions.Has(user.Role, Permission.ManageProducts))
            throw new BusinessRuleException(Loc.T("Err.PhotoNotAllowed"));
        if (!await db.Products.AnyAsync(p => p.Id == productId, ct)) throw new BusinessRuleException(Loc.T("Err.ProductNotFound"));

        var photo = await db.ProductPhotos.FirstOrDefaultAsync(p => p.ProductId == productId, ct);
        if (image is not { Length: > 0 })
        {
            if (photo is null) return;
            db.ProductPhotos.Remove(photo);
        }
        else if (photo is null)
        {
            db.ProductPhotos.Add(new ProductPhoto { ProductId = productId, Image = image, UpdatedAt = DateTime.Now });
        }
        else
        {
            photo.Image = image;
            photo.UpdatedAt = DateTime.Now;
        }
        await db.SaveChangesAsync(ct);
    }
}
