using AndroidX.Camera.View;
using Android.Runtime;
using DeckLab.Domain;
using Microsoft.Maui.Handlers;
using Xamarin.Google.MLKit.Vision.Common;
using Xamarin.Google.MLKit.Vision.Text;
using Xamarin.Google.MLKit.Vision.Text.Latin;
using PlatformTask = Android.Gms.Tasks.Task;
using GoogleText = Xamarin.Google.MLKit.Vision.Text.Text;

namespace DeckLab.Client;

public sealed class CardCameraHandler : ViewHandler<CardCamera,PreviewView>
{
    public CardCameraHandler() : base(new PropertyMapper<CardCamera,CardCameraHandler>(ViewMapper)) { }
    LifecycleCameraController? controller;
    ITextRecognizer? reader;

    protected override PreviewView CreatePlatformView()
    {
        var preview = new PreviewView(Context);
        preview.SetImplementationMode(PreviewView.ImplementationMode.Compatible!);
        return preview;
    }

    public void Start()
    {
        if (controller != null) return;
        var owner = Platform.CurrentActivity as AndroidX.Lifecycle.ILifecycleOwner
            ?? throw new InvalidOperationException();
        controller = new LifecycleCameraController(Context);
        controller.SetEnabledUseCases(0);
        PlatformView.Controller = controller;
        controller.BindToLifecycle(owner);
        reader = TextRecognition.GetClient(TextRecognizerOptions.DefaultOptions!);
    }

    public void Stop()
    {
        if (controller == null) return;
        PlatformView.Controller = null;
        controller.Unbind();
        controller.Dispose();
        controller = null;
        reader?.Close();
        reader?.Dispose();
        reader = null;
    }

    protected override void DisconnectHandler(PreviewView platformView)
    {
        Stop();
        base.DisconnectHandler(platformView);
    }

    sealed class Completion : Java.Lang.Object, Android.Gms.Tasks.IOnCompleteListener
    {
        public readonly TaskCompletionSource<string> Result = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public void OnComplete(PlatformTask task)
        {
            try
            {
                if (task.IsSuccessful && task.Result?.JavaCast<GoogleText>() is { } text)
                    Result.TrySetResult(text.GetText() ?? "");
                else Result.TrySetException(new InvalidOperationException());
            }
            catch (Exception error) { Result.TrySetException(error); }
        }
    }

    public async Task<(string Text,ScanFrame Frame)?> Read()
    {
        if (reader == null) return null;
        using var bitmap = PlatformView.Bitmap;
        if (bitmap == null || bitmap.Width<40 || bitmap.Height<40) return null;
        int width=bitmap.Width,height=bitmap.Height;
        int[] pixels=new int[width*height];
        bitmap.GetPixels(pixels,0,width,0,0,width,height);
        var frame=Task.Run(()=>new ScanFrame(width,height,pixels));
        using var image = InputImage.FromBitmap(bitmap,0);
        using var callback = new Completion();
        using var work = reader.Process(image!);
        work.AddOnCompleteListener(callback);
        string text;
        try { text=await callback.Result.Task; }
        catch (InvalidOperationException) { text=""; }
        return (text,await frame);
    }
}
