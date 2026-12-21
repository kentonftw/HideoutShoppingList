using System.Text.Json.Serialization;
using SPTarkov.DI.Annotations;
using SPTarkov.Server.Core.DI;
using SPTarkov.Server.Core.Helpers.Profile;
using SPTarkov.Server.Core.Models.Common;
using SPTarkov.Server.Core.Models.Eft.Common;
using SPTarkov.Server.Core.Models.Eft.Common.Tables;
using SPTarkov.Server.Core.Models.Enums.Hideout;
using SPTarkov.Server.Core.Models.Spt.Mod;
using SPTarkov.Server.Core.Models.Spt.Tables;
using SPTarkov.Server.Core.Services.Locales;
using SPTarkov.Server.Core.Utils;
using Range = SemanticVersioning.Range;
using Version = SemanticVersioning.Version;

namespace HideoutShoppingList;

public record HideoutShoppingListMetadata : IModMetadata
{
    public string ModGuid { get; init; } = "com.kentonftw.hideoutshoppinglist";
    public string Name { get; init; } = "Hideout Shopping List";
    public string Author { get; init; } = "Kentonftw";
    public List<string> Contributors { get; init; } = new();
    public Version Version { get; init; } = new("1.0.2");
    public Range SptVersion { get; init; } = new("~4.1.0");
    public bool HasPrepatcher { get; init; } = false;
    public List<string> Incompatibilities { get; init; } = new();
    public Dictionary<string, Range> ModDependencies { get; init; } = new();
    public string Url { get; init; } = "https://github.com/kentonftw/HideoutShoppingList";
    public string License { get; init; } = "MIT";
}

/// <summary>Registers the route the client plugin calls.</summary>
[Injectable]
public class HideoutShoppingListRouter : StaticRouter
{
    public const string Route = "/hideoutshoppinglist/get";

    public HideoutShoppingListRouter(JsonUtil jsonUtil, HideoutShoppingListService service)
        : base(jsonUtil, new List<RouteAction>
        {
            new RouteAction<EmptyRequestData>(Route,
                (url, info, sessionId, output, cancellationToken) =>
                    new ValueTask<string>(service.GetListJson(sessionId)))
        })
    {
    }
}

/// <summary>
/// Works out the items still needed for the next level of every hideout station,
/// using the player's saved profile (so in raid it reflects the stash as it was when the raid started).
/// </summary>
[Injectable]
public class HideoutShoppingListService(
    ProfileHelper profileHelper,
    HideoutTable hideoutTable,
    LocaleService localeService,
    HttpResponseUtil httpResponseUtil)
{
    public string GetListJson(MongoId sessionId)
    {
        try
        {
            return httpResponseUtil.NoBody(Build(sessionId));
        }
        catch (Exception ex)
        {
            return httpResponseUtil.NoBody(new ShoppingListResponse { Error = ex.ToString() });
        }
    }

    private ShoppingListResponse Build(MongoId sessionId)
    {
        var response = new ShoppingListResponse();
        PmcData pmc = profileHelper.GetPmcProfile(sessionId);
        if (pmc?.Inventory?.Items == null || pmc.Hideout?.Areas == null)
        {
            response.Error = "No PMC profile or hideout found for this session.";
            return response;
        }

        Dictionary<string, string> locale = GetLocale();

        // ---- Count what's in the stash (all, and found-in-raid only) ----
        var haveAll = new Dictionary<string, int>();
        var haveFir = new Dictionary<string, int>();
        string stashId = pmc.Inventory.Stash?.ToString();
        if (!string.IsNullOrEmpty(stashId))
        {
            var children = new Dictionary<string, List<Item>>();
            foreach (Item item in pmc.Inventory.Items)
            {
                if (string.IsNullOrEmpty(item.ParentId)) continue;
                if (!children.TryGetValue(item.ParentId, out var list))
                    children[item.ParentId] = list = new List<Item>();
                list.Add(item);
            }

            var queue = new Queue<string>();
            queue.Enqueue(stashId);
            var seen = new HashSet<string>();
            while (queue.Count > 0)
            {
                string parent = queue.Dequeue();
                if (!seen.Add(parent) || !children.TryGetValue(parent, out var kids)) continue;
                foreach (Item kid in kids)
                {
                    string tpl = kid.Template.ToString();
                    int stack = (int)Math.Max(1, kid.Upd?.StackObjectsCount ?? 1);
                    haveAll[tpl] = haveAll.GetValueOrDefault(tpl) + stack;
                    if (kid.Upd?.SpawnedInSession == true)
                        haveFir[tpl] = haveFir.GetValueOrDefault(tpl) + stack;
                    queue.Enqueue(kid.Id.ToString());
                }
            }
        }

        // ---- Player's current station levels ----
        var playerAreas = new Dictionary<HideoutAreas, BotHideoutArea>();
        foreach (BotHideoutArea area in pmc.Hideout.Areas)
            playerAreas[area.Type] = area;

        // ---- Next level of each station ----
        foreach (var area in hideoutTable.Areas ?? new())
        {
            if (area.IsEnabled == false || area.Type == null || area.Stages == null) continue;
            HideoutAreas type = area.Type.Value;

            playerAreas.TryGetValue(type, out BotHideoutArea playerArea);
            if (playerArea?.Constructing == true) continue; // items already handed in

            int currentLevel = playerArea?.Level ?? 0;
            int nextLevel = currentLevel + 1;
            if (!area.Stages.TryGetValue(nextLevel.ToString(), out var stage) || stage?.Requirements == null)
                continue; // maxed out

            var station = new StationEntry
            {
                Name = AreaName(locale, type),
                Level = nextLevel
            };

            foreach (var req in stage.Requirements)
            {
                switch (req.Type)
                {
                    case "Item":
                        if ((req.Count ?? 0) <= 0) break;
                        string tpl = req.TemplateId.ToString();
                        bool fir = req.IsSpawnedInSession == true;
                        station.Items.Add(new ItemEntry
                        {
                            Tpl = tpl,
                            Name = Lookup(locale, $"{tpl} Name") ?? tpl,
                            ShortName = Lookup(locale, $"{tpl} ShortName"),
                            Count = req.Count ?? 0,
                            Have = fir ? haveFir.GetValueOrDefault(tpl) : haveAll.GetValueOrDefault(tpl),
                            Fir = fir,
                            Tool = req.IsFunctional == true
                        });
                        break;

                    case "Area":
                        if (req.AreaType == null) break;
                        var otherType = (HideoutAreas)req.AreaType.Value;
                        int otherLevel = playerAreas.TryGetValue(otherType, out var other) ? other.Level ?? 0 : 0;
                        if (otherLevel < (req.RequiredLevel ?? 0))
                            station.LockedBy.Add($"{AreaName(locale, otherType)} {req.RequiredLevel}");
                        break;

                    case "TraderLoyalty":
                        int ll = 0;
                        if (pmc.TradersInfo != null && pmc.TradersInfo.TryGetValue(req.TraderId, out var trader))
                            ll = trader?.LoyaltyLevel ?? 0;
                        if (ll < (req.LoyaltyLevel ?? 0))
                            station.LockedBy.Add($"{Lookup(locale, $"{req.TraderId} Nickname") ?? "Trader"} LL{req.LoyaltyLevel}");
                        break;

                    case "Skill":
                        int skillLevel = 0;
                        var skill = pmc.Skills?.Common?.FirstOrDefault(s =>
                            string.Equals(s.Id.ToString(), req.SkillName, StringComparison.OrdinalIgnoreCase));
                        if (skill != null) skillLevel = (int)(skill.Progress / 100);
                        if (skillLevel < (req.SkillLevel ?? 0))
                            station.LockedBy.Add($"{req.SkillName} {req.SkillLevel}");
                        break;
                }
            }

            if (station.Items.Count > 0)
                response.Stations.Add(station);
        }

        response.Stations.Sort((a, b) => string.Compare(a.Name, b.Name, StringComparison.OrdinalIgnoreCase));
        return response;
    }

    private Dictionary<string, string> GetLocale()
    {
        try
        {
            return localeService.GetLocaleDb(localeService.GetDesiredGameLocale())
                   ?? localeService.GetLocaleDb("en")
                   ?? new Dictionary<string, string>();
        }
        catch
        {
            try { return localeService.GetLocaleDb("en") ?? new Dictionary<string, string>(); }
            catch { return new Dictionary<string, string>(); }
        }
    }

    private static string Lookup(Dictionary<string, string> locale, string key)
        => locale.TryGetValue(key, out var value) && !string.IsNullOrWhiteSpace(value) && value != "None" ? value : null;

    private static string AreaName(Dictionary<string, string> locale, HideoutAreas type)
        => Lookup(locale, $"hideout_area_{(int)type}_name") ?? type.ToString();
}

public class ShoppingListResponse
{
    [JsonPropertyName("error")] public string Error { get; set; }
    [JsonPropertyName("stations")] public List<StationEntry> Stations { get; set; } = new();
}

public class StationEntry
{
    [JsonPropertyName("name")] public string Name { get; set; }
    [JsonPropertyName("level")] public int Level { get; set; }
    [JsonPropertyName("lockedBy")] public List<string> LockedBy { get; set; } = new();
    [JsonPropertyName("items")] public List<ItemEntry> Items { get; set; } = new();
}

public class ItemEntry
{
    [JsonPropertyName("tpl")] public string Tpl { get; set; }
    [JsonPropertyName("name")] public string Name { get; set; }
    [JsonPropertyName("shortName")] public string ShortName { get; set; }
    [JsonPropertyName("count")] public int Count { get; set; }
    [JsonPropertyName("have")] public int Have { get; set; }
    [JsonPropertyName("fir")] public bool Fir { get; set; }
    [JsonPropertyName("tool")] public bool Tool { get; set; }
}
