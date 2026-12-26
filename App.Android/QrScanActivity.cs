#pragma warning disable CA1422, CS0618 // APIs de Camera2/insets "obsoletas" que seguem valendo e funcionam em todas as versões
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Android;
using Android.App;
using Android.Content;
using Android.Content.PM;
using Android.Graphics;
using Android.Hardware.Camera2;
using Android.Hardware.Camera2.Params;
using Android.Media;
using Android.OS;
using Android.Runtime;
using Android.Util;
using Android.Views;
using Android.Widget;
using Java.Lang;
using Vault.Core.Totp;
using Exception = System.Exception;

namespace Kavra.Android;

/// <summary>Leva o resultado da <see cref="QrScanActivity"/> de volta para quem pediu a leitura.</summary>
public static class QrScanBroker
{
    private static TaskCompletionSource<string?>? _pending;

    /// <summary>Abre a tela da câmera e espera o texto do QR (null = cancelado).</summary>
    public static Task<string?> ScanAsync()
    {
        var host = KavraActivity.Current ?? throw new InvalidOperationException("O app não está em primeiro plano.");
        _pending?.TrySetResult(null);
        var tcs = _pending = new TaskCompletionSource<string?>(TaskCreationOptions.RunContinuationsAsynchronously);
        host.StartActivity(new Intent(host, typeof(QrScanActivity)));
        return tcs.Task;
    }

    internal static void Deliver(string? text) => _pending?.TrySetResult(text);
    internal static void Fail(string message) => _pending?.TrySetException(new InvalidOperationException(message));
}

/// <summary>
/// Tela cheia com a câmera traseira (Camera2, sem bibliotecas extras) que procura um QR code de TOTP/migração.
/// Pede a permissão CAMERA na hora; nada do que a câmera vê é gravado.
/// </summary>
[Activity(Exported = false, Theme = "@android:style/Theme.Material.NoActionBar", ScreenOrientation = ScreenOrientation.Portrait,
    ConfigurationChanges = ConfigChanges.Orientation | ConfigChanges.ScreenSize | ConfigChanges.UiMode)]
public sealed class QrScanActivity : Activity, ISurfaceHolderCallback
{
    private const int RequestCamera = 41;

    private SurfaceView? _surface;
    private FrameLayout? _frame;
    private TextView? _hint;
    private bool _surfaceReady, _delivered;
    private Size? _previewSize;

    private HandlerThread? _thread;
    private Handler? _handler;
    private CameraDevice? _camera;
    private CameraCaptureSession? _session;
    private ImageReader? _reader;

    protected override void OnCreate(Bundle? savedInstanceState)
    {
        base.OnCreate(savedInstanceState);
        Window?.AddFlags(WindowManagerFlags.KeepScreenOn);

        var root = new FrameLayout(this);
        root.SetBackgroundColor(Color.Black);
        _frame = new FrameLayout(this);
        _surface = new SurfaceView(this);
        _frame.AddView(_surface, new FrameLayout.LayoutParams(-1, -1));
        root.AddView(_frame, new FrameLayout.LayoutParams(-1, -1, GravityFlags.Center));

        float dp = Resources!.DisplayMetrics!.Density;
        _hint = new TextView(this) { Text = "Aponte a câmera para o QR code" };
        _hint.SetTextColor(Color.White);
        _hint.SetBackgroundColor(Color.Argb(160, 0, 0, 0));
        _hint.Gravity = GravityFlags.Center;
        _hint.SetPadding((int)(16 * dp), (int)(12 * dp), (int)(16 * dp), (int)(12 * dp));
        root.AddView(_hint, new FrameLayout.LayoutParams(-1, -2, GravityFlags.Top));

        var cancel = new Button(this) { Text = "Cancelar" };
        cancel.ContentDescription = "Cancelar leitura do QR code";
        cancel.SetMinimumHeight((int)(56 * dp));
        cancel.Click += (_, _) => Finish();
        var lp = new FrameLayout.LayoutParams((int)(220 * dp), -2, GravityFlags.Bottom | GravityFlags.CenterHorizontal);
        lp.BottomMargin = (int)(24 * dp);
        root.AddView(cancel, lp);

        // Android 15+ desenha por baixo das barras do sistema: afasta os controles delas.
        root.SetOnApplyWindowInsetsListener(new InsetsListener(_hint, lp, cancel, dp));
        SetContentView(root);
        _surface.Holder!.AddCallback(this);
    }

    private sealed class InsetsListener(TextView hint, FrameLayout.LayoutParams cancelLp, Button cancel, float dp)
        : Java.Lang.Object, View.IOnApplyWindowInsetsListener
    {
        public WindowInsets OnApplyWindowInsets(View? v, WindowInsets? insets)
        {
            if (insets is null) return insets!;
            hint.SetPadding((int)(16 * dp), insets.SystemWindowInsetTop + (int)(12 * dp), (int)(16 * dp), (int)(12 * dp));
            cancelLp.BottomMargin = insets.SystemWindowInsetBottom + (int)(24 * dp);
            cancel.LayoutParameters = cancelLp;
            return insets;
        }
    }

    // ---- Permissão ---------------------------------------------------------------------------------

    private bool HasCameraPermission => CheckSelfPermission(Manifest.Permission.Camera) == Permission.Granted;

    protected override void OnResume()
    {
        base.OnResume();
        if (!HasCameraPermission)
        {
            RequestPermissions([Manifest.Permission.Camera], RequestCamera);
            return;
        }
        PrepareSurface();
    }

    public override void OnRequestPermissionsResult(int requestCode, string[] permissions, Permission[] grantResults)
    {
        base.OnRequestPermissionsResult(requestCode, permissions, grantResults);
        if (requestCode != RequestCamera) return;
        if (grantResults.Length > 0 && grantResults[0] == Permission.Granted) PrepareSurface();
        else
        {
            QrScanBroker.Fail("Sem permissão da câmera. Libere em Configurações do Android > Apps > Kavra > Permissões, ou leia o QR de uma imagem.");
            _delivered = true;
            Finish();
        }
    }

    // ---- Superfície --------------------------------------------------------------------------------

    public void SurfaceCreated(ISurfaceHolder holder) => PrepareSurface();

    public void SurfaceChanged(ISurfaceHolder holder, [GeneratedEnum] Format format, int width, int height)
    {
        // Só abre a câmera quando a superfície já tem o tamanho final (SetFixedSize recria a superfície).
        if (_previewSize is { } size && width == size.Width && height == size.Height)
        {
            _surfaceReady = true;
            OpenCameraIfReady();
        }
    }

    public void SurfaceDestroyed(ISurfaceHolder holder) { _surfaceReady = false; CloseCamera(); }

    protected override void OnPause()
    {
        CloseCamera();
        base.OnPause();
    }

    protected override void OnDestroy()
    {
        if (!_delivered) QrScanBroker.Deliver(null);
        base.OnDestroy();
    }

    // ---- Câmera ------------------------------------------------------------------------------------

    private string? _cameraId;
    private int _generation; // identifica a "rodada" da câmera: callbacks de rodadas antigas são ignoradas

    /// <summary>Escolhe a câmera e o tamanho do quadro e fixa a superfície nele; a câmera abre depois, em SurfaceChanged.</summary>
    private void PrepareSurface()
    {
        if (!HasCameraPermission) return;
        try
        {
            if (_previewSize is null)
            {
                var manager = (CameraManager)GetSystemService(CameraService)!;
                var ids = manager.GetCameraIdList();
                _cameraId = ids.FirstOrDefault(i =>
                    manager.GetCameraCharacteristics(i).Get(CameraCharacteristics.LensFacing) is Java.Lang.Integer f
                    && f.IntValue() == (int)LensFacing.Back) ?? ids.FirstOrDefault();
                if (_cameraId is null) { Fail("Este aparelho não tem câmera."); return; }

                var map = (StreamConfigurationMap?)manager.GetCameraCharacteristics(_cameraId).Get(CameraCharacteristics.ScalerStreamConfigurationMap);
                var sizes = map?.GetOutputSizes((int)ImageFormatType.Yuv420888) ?? [];
                // Resolução média: o suficiente para um QR e leve para decodificar a cada quadro.
                _previewSize = sizes.Where(s => s.Width <= 1280 && s.Height <= 960).OrderByDescending(s => s.Width * s.Height).FirstOrDefault()
                               ?? sizes.OrderBy(s => s.Width * s.Height).FirstOrDefault();
                if (_previewSize is null) { Fail("A câmera não oferece um formato que o app consiga ler."); return; }
                FitPreview(_previewSize);
            }

            var frame = _surface!.Holder!.SurfaceFrame!;
            if (frame.Width() == _previewSize.Width && frame.Height() == _previewSize.Height)
            {
                _surfaceReady = true; // já está no tamanho certo (ex.: voltou do pedido de permissão)
                OpenCameraIfReady();
            }
            else _surface.Holder.SetFixedSize(_previewSize.Width, _previewSize.Height);
        }
        catch (Exception ex) when (ex is CameraAccessException or Java.Lang.SecurityException or Java.Lang.IllegalArgumentException)
        {
            Fail("Não foi possível abrir a câmera.");
        }
    }

    private void OpenCameraIfReady()
    {
        if (!_surfaceReady || !HasCameraPermission || _camera is not null || _thread is not null || _previewSize is null || _cameraId is null)
            return;
        try
        {
            var manager = (CameraManager)GetSystemService(CameraService)!;
            var gen = ++_generation;
            _thread = new HandlerThread("kavra-qr");
            _thread.Start();
            _handler = new Handler(_thread.Looper!);
            _reader = ImageReader.NewInstance(_previewSize.Width, _previewSize.Height, ImageFormatType.Yuv420888, 3)!;
            _reader.SetOnImageAvailableListener(new FrameListener(this), _handler);
            manager.OpenCamera(_cameraId, new DeviceCallback(this, gen), _handler);
        }
        catch (Exception ex) when (ex is CameraAccessException or Java.Lang.SecurityException or Java.Lang.IllegalArgumentException)
        {
            Fail("Não foi possível abrir a câmera.");
        }
    }

    /// <summary>O sensor entrega paisagem e a tela é retrato: ajusta a proporção da área da prévia (sem distorcer).</summary>
    private void FitPreview(Size size)
    {
        _frame!.Post(() =>
        {
            var parent = (View)_frame.Parent!;
            double ratio = (double)size.Height / size.Width; // largura/altura em retrato
            int w = parent.Width, h = (int)(w / ratio);
            if (h > parent.Height) { h = parent.Height; w = (int)(h * ratio); }
            _frame.LayoutParameters = new FrameLayout.LayoutParams(w, h, GravityFlags.Center);
        });
    }

    private void StartSession(CameraDevice camera, int gen)
    {
        if (gen != _generation) { camera.Close(); return; }
        if (_surface?.Holder?.Surface is not { IsValid: true } previewSurface || _reader?.Surface is not { } readerSurface)
        {
            camera.Close();
            return;
        }
        _camera = camera;
        var builder = camera.CreateCaptureRequest(CameraTemplate.Preview)!;
        builder.AddTarget(previewSurface);
        builder.AddTarget(readerSurface);
        builder.Set(CaptureRequest.ControlAfMode!, (int)ControlAFMode.ContinuousPicture);
        camera.CreateCaptureSession([previewSurface, readerSurface], new SessionCallback(this, builder, gen), _handler);
    }

    private void OnFrame(ImageReader reader)
    {
        Image? image = null;
        byte[] y;
        int width, height, rowStride;
        try
        {
            image = reader.AcquireLatestImage();
            if (image is null || _delivered) return;
            var plane = image.GetPlanes()![0];
            var buffer = plane.Buffer!;
            y = new byte[buffer.Remaining()];
            buffer.Get(y);
            (width, height, rowStride) = (image.Width, image.Height, plane.RowStride);
        }
        catch (Java.Lang.IllegalStateException) { return; } // leitor fechado ou sem quadro livre: tenta o próximo
        finally
        {
            image?.Close(); // Dispose() do C# NÃO fecha o Image do Java: sem isto os quadros se acumulam e o app cai
        }

        string? text;
        try { text = QrReader.DecodeLuminance(y, width, height, rowStride); }
        catch (Exception) { return; } // quadro ruim: tenta o próximo
        if (QrReader.Classify(text) == QrContentKind.Unknown)
        {
            if (text is not null) RunOnUiThread(() => _hint!.Text = "Este QR code não é de verificação em duas etapas. Procurando outro...");
            return;
        }
        _delivered = true;
        QrScanBroker.Deliver(text);
        RunOnUiThread(Finish);
    }

    private void Fail(string message)
    {
        _delivered = true;
        QrScanBroker.Fail(message);
        RunOnUiThread(Finish);
    }

    private void CloseCamera()
    {
        try { _session?.Close(); } catch (Exception) { }
        try { _camera?.Close(); } catch (Exception) { }
        try { _reader?.Close(); } catch (Exception) { }
        _generation++; // invalida callbacks pendentes da rodada que está sendo fechada
        _session = null; _camera = null; _reader = null;
        _thread?.QuitSafely();
        _thread = null; _handler = null;
    }

    private sealed class FrameListener(QrScanActivity owner) : Java.Lang.Object, ImageReader.IOnImageAvailableListener
    {
        public void OnImageAvailable(ImageReader? reader) { if (reader is not null) owner.OnFrame(reader); }
    }

    private sealed class DeviceCallback(QrScanActivity owner, int gen) : CameraDevice.StateCallback
    {
        public override void OnOpened(CameraDevice camera) => owner.StartSession(camera, gen);
        public override void OnDisconnected(CameraDevice camera) => camera.Close();
        public override void OnError(CameraDevice camera, [GeneratedEnum] CameraError error)
        {
            camera.Close();
            if (gen == owner._generation) owner.Fail("A câmera está em uso por outro app ou indisponível.");
        }
    }

    private sealed class SessionCallback(QrScanActivity owner, CaptureRequest.Builder builder, int gen) : CameraCaptureSession.StateCallback
    {
        public override void OnConfigured(CameraCaptureSession session)
        {
            if (gen != owner._generation) { session.Close(); return; } // sessão de uma rodada já encerrada
            owner._session = session;
            try { session.SetRepeatingRequest(builder.Build()!, null, owner._handler); }
            catch (Java.Lang.Exception) { owner.Fail("Não foi possível iniciar a câmera."); }
        }

        public override void OnConfigureFailed(CameraCaptureSession session) { if (gen == owner._generation) owner.Fail("Não foi possível iniciar a câmera."); }
    }
}
