namespace Icarus;

/// <summary>
/// Gives the Icarus a Steam Workshop tag, so players can share its liveries through the game's own uploader: that
/// refuses a livery whose aircraft has no tag (AircraftLiveryMod.TryGetItem) and otherwise sends the tag to Steam beside
/// "Aircraft Livery". Like every stock aircraft's, the tag is the display name. The authored definition is cloned from the
/// FS-12 Revoker and carries the Revoker's tag, which offers Revoker liveries on the Icarus. So the tag is replaced here,
/// once, as soon as Blueprinter has put the Icarus in the encyclopedia. A livery matches the Icarus when its meta.json's
/// Aircraft is this tag or the display name (LiveryMetaData.CheckAircraft), so the kit's builder writes that name.
/// </summary>
static class LiveryWorkshopTag
{
    public const string Tag = "F-204 Icarus II";

    static bool applied;

    internal static void Update(IcarusLog log)
    {
        if (applied || Encyclopedia.Lookup == null ||
            !Encyclopedia.Lookup.TryGetValue(IcarusPlugin.JsonKey, out UnitDefinition definition)) return;
        applied = true;
        definition.WorkshopTag = Tag;
        log.Info($"workshop tag: {definition.jsonKey} liveries upload tagged '{definition.WorkshopTag}'");
    }
}
