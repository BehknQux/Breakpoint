using UnityEditor.Recorder;
using UnityEditor.Recorder.Input;

/// <summary>Sunum videoları için oyun görüntüsünü MP4 olarak kaydeder; eval komutlarından Start/Stop ile çağrılır.</summary>
public static class DemoCapture
{
    static RecorderController controller;
    static UnityEngine.Transform[] followed;
    static UnityEngine.Vector3 followOffset;
    static float followPitch;

    /// <summary>Kamerayı her karede verilen botların ortasına, sabit uzaklık ve eğimle yumuşakça taşır; boş dizi takibi bitirir.</summary>
    public static void Follow(UnityEngine.Transform[] targets, UnityEngine.Vector3 offset, float pitch)
    {
        UnityEditor.EditorApplication.update -= FollowTick;
        followed = targets; followOffset = offset; followPitch = pitch;
        if (targets != null && targets.Length > 0) UnityEditor.EditorApplication.update += FollowTick;
    }

    static void FollowTick()
    {
        var cam = UnityEngine.Camera.main;
        if (!UnityEngine.Application.isPlaying || cam == null) { UnityEditor.EditorApplication.update -= FollowTick; return; }
        var center = UnityEngine.Vector3.zero; int n = 0;
        foreach (var t in followed) if (t != null && t.gameObject.activeInHierarchy) { center += t.position; n++; }
        if (n == 0) return;
        var goal = center / n + followOffset;
        cam.transform.position = UnityEngine.Vector3.Lerp(cam.transform.position, goal, 0.04f);
        cam.transform.rotation = UnityEngine.Quaternion.Euler(followPitch, 0f, 0f);
    }

    /// <summary>Oyun görüntüsünü Screenshots/demo/name.mp4 dosyasına kaydetmeye başlar (oynatma modunda çağrılmalı).</summary>
    public static string Start(string name, int width = 1280, int height = 720)
    {
        Stop();
        var movie = UnityEngine.ScriptableObject.CreateInstance<MovieRecorderSettings>();
        movie.Enabled = true;
        movie.OutputFile = System.IO.Path.GetFullPath("Screenshots/demo/" + name);
        movie.ImageInputSettings = new GameViewInputSettings { OutputWidth = width, OutputHeight = height };
        movie.FrameRate = 30;
        var settings = UnityEngine.ScriptableObject.CreateInstance<RecorderControllerSettings>();
        settings.AddRecorderSettings(movie);
        settings.SetRecordModeToManual();
        settings.FrameRate = 30;
        controller = new RecorderController(settings);
        controller.PrepareRecording();
        return controller.StartRecording() ? movie.OutputFile : "failed";
    }

    /// <summary>Süren kaydı bitirir ve dosyayı kapatır.</summary>
    public static void Stop()
    {
        if (controller != null && controller.IsRecording()) controller.StopRecording();
        controller = null;
    }
}
