using HarmonyLib;
using Photon.Pun;
using System.Reflection;

namespace REPOLib.Extensions;

internal static class PhotonViewExtensions
{
    private static readonly FieldInfo _instantiationDataField = AccessTools.Field(typeof(PhotonView), "instantiationDataField");

    public static void SetInstantiationData(this PhotonView photonView, object[]? data)
    {
        if (photonView == null || data == null)
            return;

        _instantiationDataField.SetValue(photonView, data);
    }
}
