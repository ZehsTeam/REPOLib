using ExitGames.Client.Photon;
using Photon.Pun;
using Photon.Realtime;
using REPOLib.Extensions;
using Sirenix.Serialization;
using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using UnityEngine;

namespace REPOLib.Modules;

#pragma warning disable CS1591 // Missing XML comment for publicly visible type or member

/// <summary>
/// <see cref="RaiseEventOptions"/> presets
/// </summary>
public static class RaiseEventOptionsPresets
{
    public static RaiseEventOptions RaiseAll => new()
    {
        Receivers = ReceiverGroup.All
    };

    public static RaiseEventOptions RaiseOthers => new()
    {
        Receivers = ReceiverGroup.Others
    };

    public static RaiseEventOptions RaiseMasterClient => new()
    {
        Receivers = ReceiverGroup.MasterClient
    };
}

public static class NetworkingEvents
{
    // Bytes 0-9 and 200-255 are taken by Photon
    // Bytes 123, 124, 199 are taken by the base game
    internal static class EventCodes
    {
        public const byte RaiseEvent = 150;
    }

    [Serializable]
    internal class CustomDataWrapper
    {
        /// <summary>
        /// <see cref="NetworkedEvent.Id"/>
        /// </summary>
        public string EventId = null!;
        public object? CustomData;
    }

    /// <summary>
    /// Key is <see cref="NetworkedEvent.Id"/>
    /// </summary>
    public static IReadOnlyDictionary<string, NetworkedEvent> Events => _events;

    /// <summary>
    /// Key is <see cref="NetworkedEvent.Id"/>
    /// </summary>
    private static readonly Dictionary<string, NetworkedEvent> _events = [];

    private static bool _initialized;

    internal static void Initialize()
    {
        if (_initialized) return;
        _initialized = true;

        PhotonNetwork.NetworkingClient.EventReceived += OnPhotonEventReceived;

        Application.quitting += () =>
        {
            PhotonNetwork.NetworkingClient.EventReceived -= OnPhotonEventReceived;
        };
    }

    internal static bool AddEvent(NetworkedEvent networkedEvent)
    {
        if (_events.ContainsKey(networkedEvent.Id))
        {
            Logger.LogError($"[{nameof(NetworkingEvents)}] Failed to add {networkedEvent}. {nameof(NetworkedEvent)} with the same id is already added.");
            return false;
        }

        _events.Add(networkedEvent.Id, networkedEvent);

        Logger.LogInfo($"[{nameof(NetworkingEvents)}] Added {networkedEvent}", extended: true);
        return true;
    }

    internal static void RaiseEvent(NetworkedEvent networkedEvent, object eventContent, RaiseEventOptions raiseEventOptions, SendOptions sendOptions)
    {
        if (!networkedEvent.IsValid)
        {
            Logger.LogError($"[{nameof(NetworkingEvents)}] Failed to raise {networkedEvent}. {nameof(NetworkedEvent)} is invalid.");
            return;
        }

        if (!SemiFunc.IsMultiplayer())
        {
            RaiseEventSingleplayer(networkedEvent, eventContent, raiseEventOptions);
            return;
        }

        var customDataWrapper = new CustomDataWrapper
        {
            EventId = networkedEvent.Id,
            CustomData = eventContent
        };

        byte[] payload = SerializationUtility.SerializeValue(customDataWrapper, DataFormat.Binary);

        PhotonNetwork.RaiseEvent(EventCodes.RaiseEvent, payload, raiseEventOptions, sendOptions);
    }

    private static void RaiseEventSingleplayer(NetworkedEvent networkedEvent, object eventContent, RaiseEventOptions raiseEventOptions)
    {
        if (raiseEventOptions.Receivers == ReceiverGroup.Others)
            return;

        var eventData = new EventData
        {
            Code = EventCodes.RaiseEvent
        };

        eventData.Parameters[eventData.SenderKey] = 1;
        eventData.Parameters[eventData.CustomDataKey] = eventContent;

        IEnumerator RunLate()
        {
            yield return null;

            try
            {
                networkedEvent.EventAction?.Invoke(eventData);
            }
            catch (Exception ex)
            {
                Logger.LogError($"[{nameof(NetworkingEvents)}] Error in handler for {networkedEvent}: {ex}");
            }
        }

        CoroutineRunner.Start(RunLate());
    }

    private static void OnPhotonEventReceived(EventData eventData)
    {
        if (eventData.Code != EventCodes.RaiseEvent)
            return;

        if (eventData.CustomData is not byte[] payload)
            return;

        CustomDataWrapper customDataWrapper;

        try
        {
            customDataWrapper = SerializationUtility.DeserializeValue<CustomDataWrapper>(payload, DataFormat.Binary);
        }
        catch
        {
            return;
        }

        if (!_events.TryGetValue(customDataWrapper.EventId, out NetworkedEvent networkedEvent))
            return;

        try
        {
            var forwarded = eventData.Clone();
            forwarded.SetCustomData(customDataWrapper.CustomData);

            networkedEvent.EventAction?.Invoke(forwarded);
        }
        catch (Exception ex)
        {
            Logger.LogError($"[{nameof(NetworkingEvents)}] Error in handler for {networkedEvent}: {ex}");
        }
    }

    #region Deprecated
    [Obsolete($"Use {nameof(Events)} instead", true)]
    public static IReadOnlyList<NetworkedEvent> CustomEvents => [.. _events.Values];

    [Obsolete($"This is not used anymore", true)]
    public static readonly byte[] ReservedEventCodes = [0, 1, 2];

    [Obsolete($"Use {nameof(RaiseEventOptionsPresets)}.{nameof(RaiseEventOptionsPresets.RaiseAll)} instead", true)]
    public static readonly RaiseEventOptions RaiseAll = RaiseEventOptionsPresets.RaiseAll;

    [Obsolete($"Use {nameof(RaiseEventOptionsPresets)}.{nameof(RaiseEventOptionsPresets.RaiseOthers)} instead", true)]
    public static readonly RaiseEventOptions RaiseOthers = RaiseEventOptionsPresets.RaiseOthers;

    [Obsolete($"Use {nameof(RaiseEventOptionsPresets)}.{nameof(RaiseEventOptionsPresets.RaiseMasterClient)} instead", true)]
    public static readonly RaiseEventOptions RaiseMasterClient = RaiseEventOptionsPresets.RaiseMasterClient;

    [Obsolete($"This is not used anymore", true)]
    public static bool IsEventCodeTaken(byte eventCode)
    {
        Logger.LogError($"This method is deprecated! {Utilities.GetStackTrace()}");
        return ReservedEventCodes.Any(x => x == eventCode);
    }
    #endregion
}

public class NetworkedEvent
{
    public string Id { get; private set; }
    public string Name { get; private set; }
    public Action<EventData> EventAction { get; private set; }

    public bool IsValid { get; private set; }

    /// <param name="name">The name must be unique among any other events you create</param>
    /// <param name="eventAction"></param>
    [MethodImpl(MethodImplOptions.NoInlining)]
    public NetworkedEvent(string name, Action<EventData> eventAction)
    {
        Assembly assembly = Assembly.GetCallingAssembly();
        string assemblyName = assembly.GetName().Name;

        Id = $"{assemblyName}/{name}";

        Name = name;
        EventAction = eventAction;
        
        IsValid = NetworkingEvents.AddEvent(this);

        if (!IsValid)
        {
            throw new Exception($"{nameof(NetworkedEvent)} is invalid");
        }
    }

    /// <summary>
    /// This method works in multiplayer and singleplayer.
    /// </summary>
    public void RaiseEvent(object eventContent, RaiseEventOptions raiseEventOptions, SendOptions sendOptions)
    {
        NetworkingEvents.RaiseEvent(this, eventContent, raiseEventOptions, sendOptions);
    }

    public override string ToString()
    {
        return $"{nameof(NetworkedEvent)} \"{Name}\" (Id: \"{Id}\")";
    }

    #region Deprecated
    [Obsolete($"Per {nameof(NetworkedEvent)} event codes are not used anymore", true)]
    public byte EventCode { get; private set; }
    #endregion
}
