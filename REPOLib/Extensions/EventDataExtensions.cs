using ExitGames.Client.Photon;
using HarmonyLib;
using System.Reflection;

namespace REPOLib.Extensions;

internal static class EventDataExtensions
{
    private static readonly FieldInfo _customDataField = AccessTools.Field(typeof(EventData), "customData");

    public static void SetCustomData(this EventData eventData, object? customData)
    {
        _customDataField.SetValue(eventData, customData);
        eventData.Parameters[eventData.CustomDataKey] = customData;
    }

    public static EventData Clone(this EventData eventData)
    {
        var clone = new EventData
        {
            Code = eventData.Code
        };

        foreach (var pair in eventData.Parameters)
        {
            clone.Parameters[pair.Key] = pair.Value;
        }

        return clone;
    }
}
