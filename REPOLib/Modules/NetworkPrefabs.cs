using Photon.Pun;
using REPOLib.Extensions;
using REPOLib.Objects;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using UnityEngine;

namespace REPOLib.Modules;

/// <summary>
/// The NetworkPrefabs module of REPOLib.
/// </summary>
public static class NetworkPrefabs
{
    /// <summary>
    /// Gets a read-only dictionary mapping network prefab IDs to their corresponding <see cref="GameObject"/>s.
    /// </summary>
    public static IReadOnlyDictionary<string, GameObject> Prefabs => _prefabs;
    private static readonly Dictionary<string, GameObject> _prefabs = [];

    /// <summary>
    /// Gets a read-only dictionary mapping network prefab IDs to their corresponding <see cref="PrefabRef"/> objects.
    /// </summary>
    public static IReadOnlyDictionary<string, PrefabRef> PrefabRefs => _prefabRefs;
    private static readonly Dictionary<string, PrefabRef> _prefabRefs = [];

    private static Transform? _inactivePrefabHolderCache;

    /// <inheritdoc cref="RegisterNetworkPrefab(string, GameObject)"/>
    public static PrefabRef? RegisterNetworkPrefab(GameObject prefab)
    {
        return RegisterNetworkPrefab(prefab.name, prefab);
    }

    /// <summary>
    /// Register a <see cref="GameObject"/> as a network prefab.
    /// </summary>
    /// <param name="prefabId">The ID for this <see cref="GameObject"/>.</param>
    /// <param name="prefab">The <see cref="GameObject"/> to register.</param>
    /// <returns>The registered network <see cref="PrefabRef"/> or null.</returns>
    public static PrefabRef? RegisterNetworkPrefab(string prefabId, GameObject prefab)
    {
        PrefabRefResponse PrefabRefResponse = RegisterNetworkPrefabInternal(prefabId, prefab);

        switch (PrefabRefResponse.Result)
        {
            case PrefabRefResult.Success:
                return PrefabRefResponse.PrefabRef;
            case PrefabRefResult.PrefabIdNullOrEmpty:
                Logger.LogError("Failed to register network prefab. PrefabId is null.");
                return null;
            case PrefabRefResult.PrefabNull:
                Logger.LogError("Failed to register network prefab. Prefab is null.");
                return null;
            case PrefabRefResult.PrefabAlreadyRegistered:
                Logger.LogWarning($"Failed to register network prefab \"{prefabId}\". Prefab is already registered.");
                return PrefabRefResponse.PrefabRef;
            case PrefabRefResult.DifferentPrefabAlreadyRegistered:
                Logger.LogError($"Failed to register network prefab \"{prefabId}\". A prefab is already registered with the same ID. (GameObject: \"{PrefabRefResponse.PrefabRef!.Prefab.name}\")");
                return null;
            default:
                return PrefabRefResponse.PrefabRef;
        }
    }

    internal static PrefabRefResponse RegisterNetworkPrefabInternal(string prefabId, GameObject prefab)
    {
        if (string.IsNullOrEmpty(prefabId))
        {
            return new PrefabRefResponse(PrefabRefResult.PrefabIdNullOrEmpty, null);
        }

        if (prefab == null)
        {
            return new PrefabRefResponse(PrefabRefResult.PrefabNull, null);
        }

        PrefabRef? existingPrefabRef = GetNetworkPrefabRef(prefabId);

        if (existingPrefabRef != null)
        {
            // This doesn't work anymore because PrefabRef`1[T].get_Prefab () uses a reference to RunManager.instance that is null during registration of network prefabs.
            //GameObject existingPrefab = existingPrefabRef.Prefab;

            GameObject existingPrefab = _prefabs[prefabId];

            if (prefab == existingPrefab)
            {
                return new PrefabRefResponse(PrefabRefResult.PrefabAlreadyRegistered, existingPrefabRef);
            }
            else
            {
                return new PrefabRefResponse(PrefabRefResult.DifferentPrefabAlreadyRegistered, existingPrefabRef);
            }
        }

        var prefabRef = new PrefabRef
        {
            prefabName = prefab.name,
            resourcePath = prefabId
        };

        _prefabs.Add(prefabId, prefab);
        _prefabRefs.Add(prefabId, prefabRef);

        return new PrefabRefResponse(PrefabRefResult.Success, prefabRef);
    }

    /// <summary>
    /// Check if a network prefab with the specified ID is registered.
    /// </summary>
    /// <param name="prefabId">The <see cref="PrefabRef"/> ID to check.</param>
    /// <returns>Whether or not the network prefab is registered.</returns>
    public static bool HasNetworkPrefab(string prefabId)
    {
        return _prefabs.ContainsKey(prefabId);
    }

    /// <summary>
    /// Gets a network <see cref="PrefabRef"/>.
    /// </summary>
    /// <param name="prefabId">The ID for the network <see cref="PrefabRef"/>.</param>
    /// <returns>The network <see cref="PrefabRef"/> or null.</returns>
    public static PrefabRef? GetNetworkPrefabRef(string prefabId)
    {
        return _prefabRefs.GetValueOrDefault(prefabId);
    }

    /// <summary>
    /// Tries to get a network <see cref="PrefabRef"/>.
    /// </summary>
    /// <param name="prefabId">The ID for the network <see cref="PrefabRef"/>.</param>
    /// <param name="prefabRef">The network <see cref="PrefabRef"/>.</param>
    /// <returns>Whether or not the network <see cref="PrefabRef"/> was found.</returns>
    public static bool TryGetNetworkPrefabRef(string prefabId, [NotNullWhen(true)] out PrefabRef? prefabRef)
    {
        prefabRef = GetNetworkPrefabRef(prefabId);
        return prefabRef != null;
    }

    internal static bool TryGetNetworkPrefab(string prefabId, [NotNullWhen(true)] out GameObject? prefab)
    {
        prefab = _prefabs.GetValueOrDefault(prefabId);
        return prefab != null;
    }

    private static Transform GetInactivePrefabHolder()
    {
        if (_inactivePrefabHolderCache != null)
            return _inactivePrefabHolderCache;

        var gameObject = new GameObject($"{MyPluginInfo.PLUGIN_NAME} InactivePrefabHolder")
        {
            hideFlags = HideFlags.HideAndDontSave
        };

        gameObject.SetActive(false);

        Object.DontDestroyOnLoad(gameObject);

        _inactivePrefabHolderCache = gameObject.transform;
        return _inactivePrefabHolderCache;
    }

    /// <summary>
    /// Spawns a network prefab.
    /// </summary>
    /// <param name="prefabRef">The <see cref="PrefabRef"/> for the <see cref="GameObject"/> to spawn.</param>
    /// <param name="position">The position where the <see cref="GameObject"/> will be spawned.</param>
    /// <param name="rotation">The rotation of the <see cref="GameObject"/>.</param>
    /// <param name="group">The interest group. See: https://doc.photonengine.com/pun/current/gameplay/interestgroups</param>
    /// <param name="data">Custom instantiation data. See: https://doc.photonengine.com/pun/current/gameplay/instantiation#custom-instantiation-data</param>
    /// <returns>The spawned <see cref="GameObject"/> or null.</returns>
    public static GameObject? SpawnNetworkPrefab(PrefabRef prefabRef, Vector3 position, Quaternion rotation, byte group = 0, object[]? data = null)
    {
        if (!prefabRef.IsValid())
        {
            Logger.LogError("Failed to spawn network prefab. PrefabRef is not valid.");
            return null;
        }

        if (!SemiFunc.IsMasterClientOrSingleplayer())
        {
            Logger.LogError($"Failed to spawn network prefab \"{prefabRef.PrefabName}\". You are not the host.");
            return null;
        }

        if (SemiFunc.IsMultiplayer())
        {
            return PhotonNetwork.InstantiateRoomObject(prefabRef.ResourcePath, position, rotation, group, data);
        }

        GameObject gameObject = Object.Instantiate(prefabRef.Prefab, position, rotation, GetInactivePrefabHolder());

        if (gameObject.TryGetComponent(out PhotonView photonView))
        {
            photonView.SetInstantiationData(data);
        }

        gameObject.transform.SetParent(null, true);

        return gameObject;
    }
}
