using System.Collections;
using RedLoader;
using SonsSdk;
using SonsSdk.Attributes;
using Sons.Items.Core;
using Sons.Inventory;
using Sons.Crafting;
using Sons.Gameplay;
using Endnight.Utilities;
using HarmonyLib;
using TheForest.Utils;
using UnityEngine;

namespace TreeSapDuctTapeMod;

public class TreeSapDuctTapeMod : SonsMod, IOnBeforeLoadSaveReceiver
{
    // Lets the mod change game functions (used for the additem command below).
    public TreeSapDuctTapeMod() => HarmonyPatchAll = true;

    // Our own item number. Game items are below 1000. Never change it later.
    private const int TreeSapId = 58310;

    private static Texture2D _icon;

    private const int ClothId = 415;
    private const int DuctTapeId = 419;

    // Moves the "result" models on the crafting mat. X = left/right, Z = down/up.
    // Bigger Z moves them further up the mat.
    private static readonly Vector3 PreviewOffset = new(0f, 0f, 0.18f);

    protected override void OnSdkInitialized() => RegisterTreeSap();

    // Must also run before a save loads, or the game drops the item from your inventory.
    public void OnBeforeLoadSave() => RegisterTreeSap();

    // Extra safety: also run when a game starts (for example a new game).
    protected override void OnGameStart()
    {
        RegisterTreeSap();
        AddInventoryModel();
        AddLeafRecipe();
        AddCraftingPreview();
        AddSapIngredient();
        AddDuctTapeRecipe();
        AddDuctTapePreview();
        AlignSapPreview(); // after the tape preview, so the tape does not move
        WatchCrafting();
    }

    // Keeps our objects alive, so Unity does not delete them while the game still uses them.
    private static readonly List<object> Pinned = new();

    // Puts a 3D blob of sap on the inventory mat.
    private static void AddInventoryModel()
    {
        if (ItemTools.GetInventoryLayoutItemGroup(TreeSapId)) return;

        var model = MakeModel();
        if (!model) return;

        var item = ItemDatabaseManager.ItemById(TreeSapId);
        new ItemTools.ItemBuilder(model, item).AddInventoryItem(new Vector3(-2.45f, 0f, 1.75f));
        UnityEngine.Object.Destroy(model);

        var group = ItemTools.GetInventoryLayoutItemGroup(TreeSapId);
        group._itemData = item;

        // Fix for a known crash in RedLoader 0.8.6 with custom inventory models.
        foreach (var r in group.GetComponentsInChildren<Endnight.Rendering.AssetReferenceRenderable>(true))
        {
            var colliders = new Il2CppSystem.Collections.Generic.List<MeshCollider>();
            var materials = new Il2CppSystem.Collections.Generic.Dictionary<Material, Material>();
            var loaded = new UnityEngine.Events.UnityEvent<Transform>();
            var unloaded = new UnityEngine.Events.UnityEvent();
            r._addedMeshColliders = colliders;
            r._swappedMaterialsCache = materials;
            r.__onRenderableLoaded_k__BackingField = loaded;
            r.__onRenderableUnloaded_k__BackingField = unloaded;
            Pinned.Add(colliders);
            Pinned.Add(materials);
            Pinned.Add(loaded);
            Pinned.Add(unloaded);
        }

        RLog.Msg("[TreeSapDuctTapeMod] Inventory model added");
    }

    // Builds the amber blob. Used on the inventory mat and as the crafting preview.
    private static GameObject MakeModel()
    {
        var shader = Shader.Find("Sons/Gui/SheenModel");
        if (!shader) shader = Shader.Find("HDRP/Lit");
        if (!shader) { RLog.Error("[TreeSapDuctTapeMod] No shader found"); return null; }

        var texture = LoadPng("TreeSap.png");
        var material = new Material(shader);
        material.SetTexture("_BaseColorMap", texture);
        material.SetTexture("_MainTex", texture);

        var mesh = MakeBlob();
        Pinned.Add(texture);
        Pinned.Add(material);
        Pinned.Add(mesh);

        var model = new GameObject("TreeSapModel") { layer = LayerMask.NameToLayer("Inventory") };
        model.AddComponent<MeshFilter>().sharedMesh = mesh;
        model.AddComponent<MeshRenderer>().sharedMaterial = material;
        model.AddComponent<BoxCollider>(); // so the mouse can click it

        return model;
    }

    // The recipe: 4 Leaves make 1 Tree Sap.
    private static void AddLeafRecipe()
    {
        const int leafId = 484;

        // The game may keep recipes after you quit to the title, so do not add it twice.
        var recipes = GameState.CraftingSystem._recipeDatabase._recipes;
        for (int i = 0; i < recipes.Count; i++)
        {
            var results = recipes[i]._resultingItems;
            if (results.Count > 0 && results[0].Id == TreeSapId) return;
        }

        new ItemTools.RecipeBuilder()
            .AddIngredient(leafId, 4)
            .AddResult(TreeSapId)
            .Animation(ItemTools.CraftAnimations.CraftedLeafArmor) // hands work with leaves
            .BuildAndAdd();

        RLog.Msg("[TreeSapDuctTapeMod] Recipe added: 4 Leaf -> 1 Tree Sap");
    }

    // The crafting mat needs a model to show what you are about to make.
    private static void AddCraftingPreview()
    {
        if (ItemTools.GetCraftingResultLayoutItemGroup(TreeSapId)) return;

        var model = MakeModel();
        if (!model) return;

        var item = ItemDatabaseManager.ItemById(TreeSapId);
        new ItemTools.ItemBuilder(model, item).AddCraftingResultItem();
        UnityEngine.Object.Destroy(model);
        ItemTools.GetCraftingResultLayoutItemGroup(TreeSapId).transform.localPosition += PreviewOffset;

        RLog.Msg("[TreeSapDuctTapeMod] Crafting preview added");
    }

    // Lets Tree Sap be placed on the crafting mat.
    private static void AddSapIngredient()
    {
        if (ItemTools.GetIngredientLayoutItemGroup(TreeSapId)) return;

        var model = MakeModel();
        if (!model) return;

        var item = ItemDatabaseManager.ItemById(TreeSapId);
        new ItemTools.ItemBuilder(model, item).AddIngredientItem();
        UnityEngine.Object.Destroy(model);

        var crafting = GameState.CraftingSystem;
        var group = ItemTools.GetIngredientLayoutItemGroup(TreeSapId);
        if (crafting._isInitialized && !crafting._ingredientLayoutItemGroups.Contains(group))
            crafting._ingredientLayoutItemGroups.Add(group);

        // Make the mouse work on the sap, so you can point at it and take it back.
        var layoutItem = group._layoutItems[0];
        foreach (var box in layoutItem.GetComponentsInChildren<BoxCollider>(true))
        {
            if (!box.name.StartsWith("TreeSapModel")) continue;

            var proxy = box.gameObject.AddComponent<MouseEventsProxy>();
            proxy._mouseEnterEvent = new UnityEngine.Events.UnityEvent();
            proxy._mouseOverEvent = new UnityEngine.Events.UnityEvent();
            proxy._mouseExitEvent = new UnityEngine.Events.UnityEvent();
            proxy._mouseEnterEvent.AddListener((UnityEngine.Events.UnityAction)layoutItem.OnMouseEnter);
            proxy._mouseOverEvent.AddListener((UnityEngine.Events.UnityAction)layoutItem.OnMouseOver);
            proxy._mouseExitEvent.AddListener((UnityEngine.Events.UnityAction)layoutItem.OnMouseExit);
            Pinned.Add(proxy._mouseEnterEvent);
            Pinned.Add(proxy._mouseOverEvent);
            Pinned.Add(proxy._mouseExitEvent);
        }

        RLog.Msg("[TreeSapDuctTapeMod] Tree Sap can be used as an ingredient");
    }

    // The recipe: 1 Tree Sap + 1 Cloth make 1 normal Duct Tape.
    private static void AddDuctTapeRecipe()
    {
        if (HasRecipeFor(DuctTapeId)) return;

        new ItemTools.RecipeBuilder()
            .AddIngredient(TreeSapId, 1)
            .AddIngredient(ClothId, 1)
            .AddResult(DuctTapeId)
            .Animation(ItemTools.CraftAnimations.CraftedLeafArmor)
            .BuildAndAdd();

        RLog.Msg("[TreeSapDuctTapeMod] Recipe added: 1 Tree Sap + 1 Cloth -> 1 Duct Tape");
    }

    // The game has no crafting preview for Duct Tape, so copy another one
    // and make it show the normal Duct Tape model.
    private static void AddDuctTapePreview()
    {
        if (ItemTools.GetCraftingResultLayoutItemGroup(DuctTapeId)) return;

        var tape = ItemTools.GetInventoryLayoutItemGroup(DuctTapeId)
            .GetComponentInChildren<ItemRenderable>(true)._baseRenderable;

        // Copy while switched off, so the copy does not start with the old item.
        var source = ItemTools.GetCraftingResultLayoutItemGroup(474).gameObject;
        bool wasActive = source.activeSelf;
        source.SetActive(false);
        var copy = UnityEngine.Object.Instantiate(source, source.transform.parent);
        source.SetActive(wasActive);

        copy.name = "DuctTapeResultLayoutGroup";
        copy.GetComponent<CraftingResultLayoutItemGroup>()._itemId = DuctTapeId;

        foreach (var tag in copy.GetComponentsInChildren<ItemLocatorTag>(true))
        {
            tag._itemId = DuctTapeId;
            tag._name = "DuctTape";
        }

        foreach (var r in copy.GetComponentsInChildren<ItemRenderable>(true))
        {
            r._baseRenderable = tape;
            r._itemId = DuctTapeId;
        }

        var sapPreview = ItemTools.GetCraftingResultLayoutItemGroup(TreeSapId);
        if (sapPreview) copy.transform.localPosition = sapPreview.transform.localPosition;
        copy.SetActive(true);

        RLog.Msg("[TreeSapDuctTapeMod] Duct Tape preview added");
    }

    // The crafting system we are already listening to.
    private static CraftingSystem _watched;

    // Ask the game to tell us when a craft has finished.
    private static void WatchCrafting()
    {
        var crafting = GameState.CraftingSystem;
        if (_watched == crafting) return;
        _watched = crafting;

        var listener = (UnityEngine.Events.UnityAction<CraftingRecipe>)(Action<CraftingRecipe>)OnCraftDone;
        crafting.OnCraftComplete.AddListener(listener);
        Pinned.Add(listener);
    }

    private static void OnCraftDone(CraftingRecipe recipe)
    {
        var results = recipe._resultingItems;
        if (results.Count > 0 && results[0].Id == TreeSapId)
            PutSapBackOnMat().RunCoro();
    }

    // Fixes a bug: freshly crafted sap did not count as an ingredient.
    // This does the same as taking it off the mat and adding it again.
    private static IEnumerator PutSapBackOnMat()
    {
        float until = Time.unscaledTime + 0.5f;
        while (Time.unscaledTime < until) yield return null;

        var crafting = GameState.CraftingSystem;
        if (!crafting.gameObject.activeInHierarchy) yield break; // inventory was closed

        crafting.StashAllCraftingResultItems();
        yield return null;

        var sap = LocalPlayer.Inventory.GetItemInstanceOfType(TreeSapId);
        if (sap != null)
        {
            var inventory = LocalPlayer.Inventory;
            int before = inventory.AmountOf(TreeSapId, false, false);
            crafting.AddIngredient(sap);
            int after = inventory.AmountOf(TreeSapId, false, false);

            // The sap on the mat must leave the inventory, or it would be free.
            if (after == before)
                inventory.RemoveItem(TreeSapId, 1, false, false, false, null, false);

            RLog.Msg($"[TreeSapMod] Sap in inventory: {before} before, {after} after adding, " +
                     $"{inventory.AmountOf(TreeSapId, false, false)} now");
        }

        RLog.Msg($"[TreeSapMod] Put crafted sap back, ingredients on mat: {crafting.CurrentIngredients.Count}");
    }

    // Put the crafted sap exactly where the ingredient sap sits,
    // so nothing seems to jump when one is swapped for the other.
    private static void AlignSapPreview()
    {
        var preview = ItemTools.GetCraftingResultLayoutItemGroup(TreeSapId);
        var ingredient = ItemTools.GetIngredientLayoutItemGroup(TreeSapId);
        if (!preview || !ingredient) return;

        var from = FindSapModel(preview.gameObject);
        var to = FindSapModel(ingredient.gameObject);
        if (!from || !to) return;

        from.rotation = to.rotation;

        float size = from.lossyScale.x;
        if (size > 0f) from.localScale *= to.lossyScale.x / size;

        preview.transform.position += to.position - from.position;
    }

    private static Transform FindSapModel(GameObject root)
    {
        foreach (var child in root.GetComponentsInChildren<Transform>(true))
            if (child.name.StartsWith("TreeSapModel")) return child;
        return null;
    }

    // Handles "additem treesap 5" and "removeitem treesap 5".
    // Returns false if the text is not about Tree Sap.
    internal static bool TryItemCommand(string args, bool remove)
    {
        if (string.IsNullOrWhiteSpace(args)) return false;

        var parts = args.Trim().Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (!parts[0].Equals("treesap", StringComparison.OrdinalIgnoreCase)) return false;

        int amount = 1;
        if (parts.Length > 1 && (!int.TryParse(parts[1], out amount) || amount < 1))
        {
            RLog.Msg("[TreeSapMod] Use: additem treesap [number] or removeitem treesap [number]");
            return true;
        }

        if (!LocalPlayer.Inventory || !ItemTools.IsItemRegistered(TreeSapId))
        {
            RLog.Msg("[TreeSapMod] Load a save first");
            return true;
        }

        amount = Math.Min(amount, 999);
        var inventory = LocalPlayer.Inventory;
        if (remove)
        {
            // Never remove more than you have.
            amount = Math.Min(amount, inventory.AmountOf(TreeSapId, false, false));
            if (amount > 0)
                inventory.RemoveItem(TreeSapId, amount, false, false, false, null, false);
            RLog.Msg($"[TreeSapMod] Removed {amount} Tree Sap");
        }
        else
        {
            inventory.AddItem(TreeSapId, amount, true, true, null);
            RLog.Msg($"[TreeSapMod] additem treesap {amount}");
        }
        return true;
    }

    private static bool HasRecipeFor(int resultId)
    {
        var recipes = GameState.CraftingSystem._recipeDatabase._recipes;
        for (int i = 0; i < recipes.Count; i++)
        {
            var results = recipes[i]._resultingItems;
            if (results.Count > 0 && results[0].Id == resultId) return true;
        }
        return false;
    }

    // Reads a picture that is packed inside our DLL when you build.
    private static Texture2D LoadPng(string fileName)
    {
        using var stream = typeof(TreeSapDuctTapeMod).Assembly.GetManifestResourceStream("TreeSapDuctTapeMod." + fileName);
        using var memory = new MemoryStream();
        stream.CopyTo(memory);

        var texture = new Texture2D(2, 2);
        ImageConversion.LoadImage(texture, memory.ToArray());
        texture.hideFlags = HideFlags.DontUnloadUnusedAsset;
        return texture;
    }

    // Builds one flat, uneven glob of resin, like a drop that has run and set.
    private static Mesh MakeBlob()
    {
        const int rings = 16, sides = 48;
        const float radius = 0.075f, height = 0.034f;
        var points = new List<Vector3>();
        var uvs = new List<Vector2>();
        var triangles = new List<int>();

        for (int i = 0; i <= rings; i++)
        for (int j = 0; j <= sides; j++)
        {
            float t = (float)i / rings; // 0 = middle, 1 = outer edge
            float a = 2f * Mathf.PI * j / sides;

            // A wavy outline, so it is not a circle.
            float edge = radius * (1f + 0.20f * Mathf.Sin(2f * a + 0.5f)
                                      + 0.13f * Mathf.Sin(3f * a + 2f)
                                      + 0.06f * Mathf.Sin(5f * a));
            float x = t * edge * Mathf.Cos(a);
            float z = t * edge * Mathf.Sin(a);

            // A rounded top with two small lumps.
            float y = Mathf.Sqrt(Mathf.Max(0f, 1f - t * t * t * t))
                      * (height * (1f - 0.45f * t * t)
                         + Lump(x, z, -0.022f, 0.012f, 0.022f, 0.014f)
                         + Lump(x, z, 0.028f, -0.018f, 0.016f, 0.010f));

            points.Add(new Vector3(x, y, z));
            uvs.Add(new Vector2(0.5f + x / (2.8f * radius), 0.5f + z / (2.8f * radius)));

            if (i == rings || j == sides) continue;
            int k = i * (sides + 1) + j;
            int next = k + sides + 1;
            triangles.AddRange(new[] { k, k + 1, next, k + 1, next + 1, next });
        }

        var mesh = new Mesh();
        mesh.vertices = points.ToArray();
        mesh.uv = uvs.ToArray();
        mesh.triangles = triangles.ToArray();
        mesh.RecalculateNormals();
        mesh.RecalculateBounds();
        mesh.hideFlags = HideFlags.DontUnloadUnusedAsset;
        return mesh;
    }

    private static float Lump(float x, float z, float centerX, float centerZ, float width, float high)
    {
        float distance = (x - centerX) * (x - centerX) + (z - centerZ) * (z - centerZ);
        return high * Mathf.Exp(-distance / (width * width));
    }

    private static void RegisterTreeSap()
    {
        // At game startup the item list may not exist yet. Try again later.
        if (ItemDatabaseManager._instance == null || ItemDatabaseManager._itemsCache == null) return;

        if (ItemTools.IsItemRegistered(TreeSapId)) return;

        if (!_icon) _icon = LoadPng("SapIcon.png");

        var item = ItemTools.CreateAndRegisterItem(
            TreeSapId, "Tree Sap", 999, _icon, "Sticky amber tree resin.");

        item._uiData._outlineIcon = LoadPng("SapIconOutline.png");

        // Allow it to be combined on the crafting mat.
        item._type |= Sons.Items.Core.Types.CraftingMaterial | Sons.Items.Core.Types.Craftable;
        item._uiData._rightClick = ItemUiData.RightClickCommands.Combine;

        // Without this the game would call more than one "Tree Saps".
        LocalizationTools.ItemsTable.AddEntry($"I_{TreeSapId}_PLURAL", "Tree Sap");

        RLog.Msg($"[TreeSapDuctTapeMod] Registered {item._name}, id {item._id}, max {item._maxAmount}");
    }
}

// Runs before the game's own additem command.
[HarmonyPatch(typeof(TheForest.DebugConsole), nameof(TheForest.DebugConsole._additem))]
internal static class AddItemPatch
{
    // false = we handled it. true = let the game handle all other items as usual.
    private static bool Prefix(string __0) => !TreeSapDuctTapeMod.TryItemCommand(__0, false);
}

// Runs before the game's own removeitem command.
[HarmonyPatch(typeof(TheForest.DebugConsole), nameof(TheForest.DebugConsole._removeitem))]
internal static class RemoveItemPatch
{
    private static bool Prefix(string __0) => !TreeSapDuctTapeMod.TryItemCommand(__0, true);
}
