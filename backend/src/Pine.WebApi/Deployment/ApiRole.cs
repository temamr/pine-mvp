using Microsoft.AspNetCore.Mvc.ApplicationParts;
using Microsoft.AspNetCore.Mvc.Controllers;

namespace Pine.WebApi;

internal sealed record ApiRole(string Name, Type[] Controllers, bool PublishesEvents = false)
{
    internal static readonly ApiRole Accounts = new("Accounts", [typeof(AuthController), typeof(ProfileController)]);
    internal static readonly ApiRole Catalog = new("Catalog", [typeof(CatalogController), typeof(MediaController)]);
    internal static readonly ApiRole Conversations = new("Conversations", [typeof(ChatController), typeof(OffersController)], true);
    internal static readonly ApiRole Notifications = new("Notifications", [typeof(NotificationsController)]);
    internal static readonly ApiRole Gateway = new("Gateway", []);
    internal static readonly ApiRole All = new("WebApi", [], true);

    internal static ApiRole From(string? value) => value?.ToLowerInvariant() switch
    {
        null or "all" => All,
        "accounts" => Accounts,
        "catalog" => Catalog,
        "conversations" => Conversations,
        "notifications" => Notifications,
        "gateway" => Gateway,
        _ => throw new InvalidOperationException($"Unknown Pine API role '{value}'")
    };
}

internal sealed class ApiRoleControllers(ApiRole role) : IApplicationFeatureProvider<ControllerFeature>
{
    public void PopulateFeature(IEnumerable<ApplicationPart> parts, ControllerFeature feature)
    {
        foreach (var controller in feature.Controllers.ToArray())
            if (!role.Controllers.Contains(controller.AsType()))
                feature.Controllers.Remove(controller);
    }
}
