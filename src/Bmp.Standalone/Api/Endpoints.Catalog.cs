using Bmp.Application.Abstractions.Messaging;
using Bmp.Application.Authorization;
using Bmp.Application.Branches;
using Bmp.Application.Catalog;
using Bmp.Application.Finance;
using Bmp.Application.Inventory;
using Bmp.Application.Purchasing;
using Bmp.Application.Reports;
using Bmp.Application.Sales;
using Bmp.Contracts;
using Bmp.Domain.Common;
using Bmp.Domain.Core;
using Bmp.Domain.Finance;
using Bmp.Domain.Inventory;
using Bmp.Domain.Purchasing;
using Bmp.Domain.Sales;

namespace Bmp.Api;

internal static partial class Endpoints
{
    private static void MapCatalogueManagement(RouteGroupBuilder v1)
    {
        v1.MapPost("/products", async (SaveProductRequest r, IHandler<CreateProductCommand, Result<Guid>> h, CancellationToken ct) =>
            {
                if (!Parse(r.ProductType, "ProductType", "MST-3", out ProductType type, out var problem)) { return problem!; }
                return ApiOutcome.From(await h.HandleAsync(new CreateProductCommand(ProductOf(r, type), r.Barcode, r.Price, r.MinPrice), ct), created => ApiOutcome.Created($"{Prefix}/products/{created}", new CreatedResponse(created)));
            })
            .WithTags("Products")
            .RequireAuthorization(Policy(Permissions.Products.Manage));

        v1.MapPut("/products/{id:guid}", async (Guid id, SaveProductRequest r, IHandler<UpdateProductCommand, Result> h, CancellationToken ct) =>
            {
                if (!Parse(r.ProductType, "ProductType", "MST-3", out ProductType type, out var problem)) { return problem!; }
                return ApiOutcome.From(await h.HandleAsync(new UpdateProductCommand(id, ProductOf(r, type)), ct));
            })
            .WithTags("Products")
            .RequireAuthorization(Policy(Permissions.Products.Manage));

        v1.MapPut("/products/{id:guid}/status", async (Guid id, ActiveRequest r, IHandler<SetProductStatusCommand, Result> h, CancellationToken ct) =>
                ApiOutcome.From(await h.HandleAsync(new SetProductStatusCommand(id, r.Active), ct)))
            .WithTags("Products")
            .RequireAuthorization(Policy(Permissions.Products.Manage));

        v1.MapPost("/products/{id:guid}/units", async (Guid id, AddProductUnitRequest r, IHandler<AddProductUnitCommand, Result> h, CancellationToken ct) =>
                ApiOutcome.From(await h.HandleAsync(new AddProductUnitCommand(id, r.UnitId, r.ConversionFactor, r.Barcode), ct)))
            .WithTags("Products")
            .RequireAuthorization(Policy(Permissions.Products.Manage));

        v1.MapDelete("/products/{id:guid}/units/{unitId:guid}", async (Guid id, Guid unitId, IHandler<RemoveProductUnitCommand, Result> h, CancellationToken ct) =>
                ApiOutcome.From(await h.HandleAsync(new RemoveProductUnitCommand(id, unitId), ct)))
            .WithTags("Products")
            .RequireAuthorization(Policy(Permissions.Products.Manage));

        v1.MapPut("/products/{id:guid}/units/{unitId:guid}/barcode", async (Guid id, Guid unitId, BarcodeRequest r, IHandler<SetProductBarcodeCommand, Result> h, CancellationToken ct) =>
                ApiOutcome.From(await h.HandleAsync(new SetProductBarcodeCommand(id, unitId, r.Barcode), ct)))
            .WithTags("Products")
            .RequireAuthorization(Policy(Permissions.Products.Manage));

        v1.MapPut("/products/{id:guid}/units/{unitId:guid}/price", async (Guid id, Guid unitId, PriceRequest r, IHandler<SetProductPriceCommand, Result> h, CancellationToken ct) =>
                ApiOutcome.From(await h.HandleAsync(new SetProductPriceCommand(id, unitId, r.Price, r.MinPrice), ct)))
            .WithTags("Products")
            .RequireAuthorization(Policy(Permissions.Products.ManagePrices));

        v1.MapPost("/categories", async (SaveCategoryRequest r, IHandler<CreateCategoryCommand, Result<Guid>> h, CancellationToken ct) =>
                ApiOutcome.From(await h.HandleAsync(new CreateCategoryCommand(r.ParentId, r.Code, r.Name, r.NameAr), ct), created => ApiOutcome.Created($"{Prefix}/categories/{created}", new CreatedResponse(created))))
            .WithTags("Categories")
            .RequireAuthorization(Policy(Permissions.Products.Manage));

        v1.MapPut("/categories/{id:guid}", async (Guid id, SaveCategoryRequest r, IHandler<UpdateCategoryCommand, Result> h, CancellationToken ct) =>
                ApiOutcome.From(await h.HandleAsync(new UpdateCategoryCommand(id, r.Name, r.NameAr, r.ParentId), ct)))
            .WithTags("Categories")
            .RequireAuthorization(Policy(Permissions.Products.Manage));

        v1.MapPut("/categories/{id:guid}/status", async (Guid id, ActiveRequest r, IHandler<SetCategoryStatusCommand, Result> h, CancellationToken ct) =>
                ApiOutcome.From(await h.HandleAsync(new SetCategoryStatusCommand(id, r.Active), ct)))
            .WithTags("Categories")
            .RequireAuthorization(Policy(Permissions.Products.Manage));

        v1.MapPost("/units", async (SaveUnitRequest r, IHandler<CreateUnitCommand, Result<Guid>> h, CancellationToken ct) =>
                ApiOutcome.From(await h.HandleAsync(new CreateUnitCommand(r.Code, r.Name, r.NameAr, r.AllowsFraction), ct), created => ApiOutcome.Created($"{Prefix}/units/{created}", new CreatedResponse(created))))
            .WithTags("Units")
            .RequireAuthorization(Policy(Permissions.Products.Manage));

        v1.MapPut("/units/{id:guid}", async (Guid id, SaveUnitRequest r, IHandler<UpdateUnitCommand, Result> h, CancellationToken ct) =>
                ApiOutcome.From(await h.HandleAsync(new UpdateUnitCommand(id, r.Name, r.NameAr, r.AllowsFraction), ct)))
            .WithTags("Units")
            .RequireAuthorization(Policy(Permissions.Products.Manage));

        v1.MapPut("/units/{id:guid}/status", async (Guid id, ActiveRequest r, IHandler<SetUnitStatusCommand, Result> h, CancellationToken ct) =>
                ApiOutcome.From(await h.HandleAsync(new SetUnitStatusCommand(id, r.Active), ct)))
            .WithTags("Units")
            .RequireAuthorization(Policy(Permissions.Products.Manage));

        v1.MapPut("/customers/{id:guid}/status", async (Guid id, ActiveRequest r, IHandler<SetCustomerStatusCommand, Result> h, CancellationToken ct) =>
                ApiOutcome.From(await h.HandleAsync(new SetCustomerStatusCommand(id, r.Active), ct)))
            .WithTags("Customers")
            .RequireAuthorization(Policy(Permissions.Customers.Manage));

        v1.MapPut("/suppliers/{id:guid}/status", async (Guid id, ActiveRequest r, IHandler<SetSupplierStatusCommand, Result> h, CancellationToken ct) =>
                ApiOutcome.From(await h.HandleAsync(new SetSupplierStatusCommand(id, r.Active), ct)))
            .WithTags("Suppliers")
            .RequireAuthorization(Policy(Permissions.Suppliers.Manage));

    }
}
