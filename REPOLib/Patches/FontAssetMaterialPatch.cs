using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Text.RegularExpressions;
using HarmonyLib;
using TMPro;
using UnityEngine;
using Object = UnityEngine.Object;

namespace REPOLib.Patches;

[HarmonyPatch]
internal static class FontAssetMaterialPatch
{
    private static readonly HashSet<Object> _legacyAssets = [];
    private static readonly Dictionary<string, Object?> _gameAssetCache = [];
    private static readonly HashSet<TMP_FontAsset> _checkedFontAssets = [];
    private static readonly int _mainTexId = Shader.PropertyToID("_MainTex");

    private static readonly AccessTools.FieldRef<TMP_Text, TMP_FontAsset> _fontAssetRef = AccessTools.FieldRefAccess<TMP_Text, TMP_FontAsset>("m_fontAsset");
    private static readonly AccessTools.FieldRef<TMP_Text, Material> _sharedMaterialRef = AccessTools.FieldRefAccess<TMP_Text, Material>("m_sharedMaterial");

    private static readonly Regex _duplicateSuffixRegex = new(@"\s+(\d+|\(\d+\))$");

    private const int MaxWalkDepth = 16;
    private static readonly Dictionary<Type, FieldInfo[]> _referenceFields = [];

    internal static bool IsLegacyBundle(string path, AssetBundle bundle)
    {
        if (bundle.isStreamedSceneAssetBundle) return false;

        string? unityVersion = ReadBundleUnityVersion(path);

        if (ConfigManager.ExtendedLogging.Value)
        {
            Logger.LogInfo($"Bundle \"{Path.GetFileName(path)}\" was built with Unity {unityVersion ?? "unknown"}.");
        }

        return unityVersion != null && IsLegacyUnityVersion(unityVersion);
    }

    internal static void RegisterLegacyBundle(string path, AssetBundle bundle)
    {
        var bundleAssets = new HashSet<Object>();
        var visited = new HashSet<Object>();

        foreach (var asset in bundle.LoadAllAssets())
        {
            CollectTextAssets(asset, bundleAssets, visited, 0);
        }

        _legacyAssets.UnionWith(bundleAssets);

        Logger.LogDebug($"Replacing TMP assets in bundle \"{Path.GetFileName(path)}\" with the game's: {(bundleAssets.Count > 0 ? string.Join(", ", bundleAssets.Select(asset => $"\"{asset.name}\"").Distinct()) : "none found")}", extended: true);
    }

    private static void CollectTextAssets(Object? obj, HashSet<Object> assets, HashSet<Object> visited, int depth)
    {
        if (obj == null || depth > MaxWalkDepth || !visited.Add(obj)) return;

        switch (obj)
        {
            case TMP_FontAsset fontAsset:
                AddFontAsset(assets, fontAsset);
                return;
            case TMP_SpriteAsset spriteAsset:
                AddSpriteAsset(assets, spriteAsset);
                return;
            case GameObject gameObject:
                // Instantiated objects may have been wired to the game's assets at runtime.
                if (gameObject.scene.IsValid()) return;

                foreach (var component in gameObject.GetComponentsInChildren<MonoBehaviour>(true))
                {
                    CollectTextAssets(component, assets, visited, depth + 1);
                }
                return;
            case TMP_Text text:
                AddFontAsset(assets, _fontAssetRef(text));
                AddSpriteAsset(assets, text.spriteAsset);
                return;
            case Component component:
                if (component.gameObject.scene.IsValid()) return;
                if (component is MonoBehaviour) WalkFields(component, assets, visited, depth);
                CollectTextAssets(component.gameObject, assets, visited, depth + 1);
                return;
            case ScriptableObject:
                WalkFields(obj, assets, visited, depth);
                return;
        }
    }

    private static void WalkFields(object obj, HashSet<Object> assets, HashSet<Object> visited, int depth)
    {
        if (depth > MaxWalkDepth) return;

        foreach (var field in GetReferenceFields(obj.GetType()))
        {
            object? value;
            try
            {
                value = field.GetValue(obj);
            }
            catch
            {
                continue;
            }

            WalkValue(value, assets, visited, depth + 1);
        }
    }

    private static void WalkValue(object? value, HashSet<Object> assets, HashSet<Object> visited, int depth)
    {
        switch (value)
        {
            case null:
            case string:
                return;
            case Object unityObject:
                CollectTextAssets(unityObject, assets, visited, depth);
                return;
            case IList list:
                foreach (var element in list)
                {
                    WalkValue(element, assets, visited, depth);
                }
                return;
            default:
                // Serializable class/struct nested inside the asset.
                WalkFields(value, assets, visited, depth);
                return;
        }
    }

    private static FieldInfo[] GetReferenceFields(Type type)
    {
        if (_referenceFields.TryGetValue(type, out var cached)) return cached;

        var fields = new List<FieldInfo>();
        for (var current = type; current != null && current != typeof(object) && current != typeof(MonoBehaviour) && current != typeof(ScriptableObject); current = current.BaseType)
        {
            foreach (var field in current.GetFields(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly))
            {
                if (field.IsNotSerialized) continue;
                if (!field.IsPublic && field.GetCustomAttribute<SerializeField>() == null) continue;
                if (CanReferenceObjects(field.FieldType)) fields.Add(field);
            }
        }

        cached = fields.ToArray();
        _referenceFields[type] = cached;
        return cached;
    }

    private static bool CanReferenceObjects(Type type)
    {
        if (type.IsArray) return CanReferenceObjects(type.GetElementType()!);
        if (type.IsGenericType && type.GetGenericTypeDefinition() == typeof(List<>)) return CanReferenceObjects(type.GetGenericArguments()[0]);
        if (typeof(Object).IsAssignableFrom(type)) return true;
        if (type.IsPrimitive || type.IsEnum || type == typeof(string)) return false;

        return (type.IsClass || (type.IsValueType && type.Namespace?.StartsWith("UnityEngine") != true)) && type.IsSerializable;
    }

    private static void AddFontAsset(HashSet<Object> assets, TMP_FontAsset? fontAsset)
    {
        if (fontAsset == null || !assets.Add(fontAsset) || fontAsset.fallbackFontAssetTable == null) return;

        foreach (var fallbackFontAsset in fontAsset.fallbackFontAssetTable)
        {
            AddFontAsset(assets, fallbackFontAsset);
        }
    }

    private static void AddSpriteAsset(HashSet<Object> assets, TMP_SpriteAsset? spriteAsset)
    {
        if (spriteAsset == null || !assets.Add(spriteAsset) || spriteAsset.fallbackSpriteAssets == null) return;

        foreach (var fallbackSpriteAsset in spriteAsset.fallbackSpriteAssets)
        {
            AddSpriteAsset(assets, fallbackSpriteAsset);
        }
    }

    [HarmonyPatch(typeof(TextMeshPro), "LoadFontAsset")]
    [HarmonyPatch(typeof(TextMeshProUGUI), "LoadFontAsset")]
    [HarmonyPrefix]
    private static void LoadFontAssetPrefix(TMP_Text __instance)
    {
        ReplaceLegacyAssets(__instance);
        RestoreMaterial(__instance.font);
    }

    private static void ReplaceLegacyAssets(TMP_Text text)
    {
        if (_legacyAssets.Count == 0) return;

        var fontAsset = text.font;
        if (fontAsset != null && _legacyAssets.Contains(fontAsset))
        {
            var gameFontAsset = GetGameAsset<TMP_FontAsset>(fontAsset.name);
            if (gameFontAsset != null)
            {
                _fontAssetRef(text) = gameFontAsset;
                _sharedMaterialRef(text) = gameFontAsset.material;
            }
        }

        var spriteAsset = text.spriteAsset;
        if (spriteAsset != null && _legacyAssets.Contains(spriteAsset))
        {
            text.spriteAsset = GetGameAsset<TMP_SpriteAsset>(spriteAsset.name);
        }
    }

    private static T? GetGameAsset<T>(string name) where T : Object
    {
        string normalizedName = NormalizeName(name);
        string cacheKey = $"{typeof(T).Name}:{normalizedName}";

        if (_gameAssetCache.TryGetValue(cacheKey, out var cached)) return cached as T;

        string resourcePath = typeof(T) == typeof(TMP_SpriteAsset) ? TMP_Settings.defaultSpriteAssetPath : TMP_Settings.defaultFontAssetPath;
        var asset = FindGameAsset(Resources.FindObjectsOfTypeAll<T>(), normalizedName)
            ?? FindGameAsset(Resources.LoadAll<T>(resourcePath ?? string.Empty), normalizedName);

        if (asset != null)
        {
            Logger.LogInfo($"Replaced legacy {typeof(T).Name} \"{name}\" with \"{asset.name}\".");
        }
        else
        {
            Logger.LogWarning($"Could not find a game {typeof(T).Name} matching legacy \"{name}\".");
        }

        _gameAssetCache[cacheKey] = asset;
        return asset;
    }

    private static T? FindGameAsset<T>(T[] assets, string normalizedName) where T : Object
    {
        return assets
            .Where(asset => asset != null && !_legacyAssets.Contains(asset))
            .FirstOrDefault(asset => NormalizeName(asset.name) == normalizedName);
    }

    private static string NormalizeName(string name)
    {
        return _duplicateSuffixRegex.Replace(name, string.Empty);
    }

    private static bool IsLegacyUnityVersion(string unityVersion)
    {
        string major = unityVersion.Split('.')[0];
        return int.TryParse(major, out int majorVersion) && majorVersion < 6000;
    }

    private static string? ReadBundleUnityVersion(string path)
    {
        try
        {
            using var reader = new BinaryReader(File.OpenRead(path));

            string signature = ReadNullTerminatedString(reader);
            if (!signature.StartsWith("Unity")) return null;

            reader.ReadUInt32();
            ReadNullTerminatedString(reader);
            return ReadNullTerminatedString(reader);
        }
        catch (Exception ex)
        {
            Logger.LogWarning($"Failed to read Unity version of bundle \"{path}\": {ex.Message}");
            return null;
        }
    }

    private static string ReadNullTerminatedString(BinaryReader reader)
    {
        var builder = new StringBuilder();

        for (int i = 0; i < 64; i++)
        {
            byte value = reader.ReadByte();
            if (value == 0) break;

            builder.Append((char)value);
        }

        return builder.ToString();
    }

    private static void RestoreMaterial(TMP_FontAsset? fontAsset)
    {
        if (fontAsset == null || !_checkedFontAssets.Add(fontAsset)) return;

        if (fontAsset.material == null)
        {
            var material = FindMaterial(fontAsset);
            if (material != null)
            {
                fontAsset.material = material;
                Logger.LogInfo($"Restored missing material \"{material.name}\" on font asset \"{fontAsset.name}\".");
            }
            else
            {
                Logger.LogWarning($"Font asset \"{fontAsset.name}\" has no material and no matching material could be found.");
            }
        }

        if (fontAsset.fallbackFontAssetTable == null) return;

        foreach (var fallbackFontAsset in fontAsset.fallbackFontAssetTable)
        {
            RestoreMaterial(fallbackFontAsset);
        }
    }

    private static Material? FindMaterial(TMP_FontAsset fontAsset)
    {
        var material = FindMaterial(fontAsset, Resources.FindObjectsOfTypeAll<Material>());
        if (material != null) return material;

        foreach (var bundle in AssetBundle.GetAllLoadedAssetBundles())
        {
            if (bundle.isStreamedSceneAssetBundle) continue;

            material = FindMaterial(fontAsset, bundle.LoadAllAssets<Material>());
            if (material != null) return material;
        }

        return null;
    }

    private static Material? FindMaterial(TMP_FontAsset fontAsset, Material[] materials)
    {
        var atlasTexture = fontAsset.atlasTextures is { Length: > 0 } ? fontAsset.atlasTexture : null;
        string expectedName = $"{fontAsset.name} Material";

        Material? atlasMatch = null;
        Material? nameMatch = null;

        foreach (var material in materials)
        {
            if (material == null) continue;

            bool hasName = material.name == expectedName;
            bool usesAtlas = atlasTexture != null
                && material.HasProperty(_mainTexId)
                && material.GetTexture(_mainTexId) == atlasTexture;

            if (hasName && usesAtlas) return material;
            if (usesAtlas && atlasMatch == null) atlasMatch = material;
            if (hasName && nameMatch == null) nameMatch = material;
        }

        return atlasMatch != null ? atlasMatch : nameMatch;
    }
}
