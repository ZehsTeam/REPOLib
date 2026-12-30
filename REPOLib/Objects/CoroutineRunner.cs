using System.Collections;
using UnityEngine;

namespace REPOLib.Modules;

#pragma warning disable CS8618 // Non-nullable field must contain a non-null value when exiting constructor. Consider adding the 'required' modifier or declaring as nullable.

internal class CoroutineRunner : MonoBehaviour
{
    private static CoroutineRunner _instance;

    internal static CoroutineRunner Spawn()
    {
        if (_instance != null)
        {
            return _instance;
        }

        var gameObject = new GameObject($"{MyPluginInfo.PLUGIN_NAME} {nameof(CoroutineRunner)}", [typeof(CoroutineRunner)])
        {
            hideFlags = HideFlags.HideAndDontSave
        };

        return gameObject.GetComponent<CoroutineRunner>();
    }

    private void Awake()
    {
        if (_instance != null && _instance != this)
        {
            Destroy(gameObject);
            return;
        }

        _instance = this;

        DontDestroyOnLoad(gameObject);
    }

    public static Coroutine Start(IEnumerator routine)
    {
        if (_instance == null)
        {
            return Spawn().StartCoroutine(routine);
        }

        return _instance.StartCoroutine(routine);
    }

    public static void Stop(IEnumerator routine)
    {
        _instance?.StopCoroutine(routine);
    }

    public static void Stop(Coroutine routine)
    {
        _instance?.StopCoroutine(routine);
    }
}
