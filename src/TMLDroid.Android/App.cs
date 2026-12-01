using Android.App;
using Android.Runtime;

namespace TMLDroid;

[Application(Label = "TMLDroid", LargeHeap = true, Icon = "@mipmap/ic_launcher", RoundIcon = "@mipmap/ic_launcher")]
public sealed class App : Application
{
    public App(IntPtr handle, JniHandleOwnership transfer) : base(handle, transfer) { }

    public override void OnCreate()
    {
        base.OnCreate();
        Paths.Init(GetExternalFilesDir(null)?.AbsolutePath ?? FilesDir!.AbsolutePath, FilesDir!.AbsolutePath, CacheDir!.AbsolutePath);
        GameEntry.Publish();
    }
}
