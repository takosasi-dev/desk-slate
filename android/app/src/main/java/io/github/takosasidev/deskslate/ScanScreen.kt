// 読み取りのタブ(T4。画面設計書 §4.5、FR-23・FR-25・D-14・D-15): バーコードと写真(どちらかは上の行の切り替え = Shell が決める)、カメラの面とファインダーの四隅、
// 履歴 20 件、撮る → 確かめ(送る・撮り直す)→ 進み具合と結果、権限を求める画面。カメラはこのタブが出ている間だけ開く(INV-13)。
// 送る・結果を受けるのは Connector(Android-A)。ここは読んで呼ぶだけで、読んだ中身はログに書かない(INV-11)。
package io.github.takosasidev.deskslate

import android.Manifest
import android.content.Context
import android.content.pm.PackageManager
import android.graphics.Bitmap
import android.os.Handler
import android.os.Looper
import android.os.SystemClock
import android.util.Size
import android.view.Surface
import androidx.activity.compose.rememberLauncherForActivityResult
import androidx.activity.result.contract.ActivityResultContracts
import androidx.annotation.StringRes
import androidx.camera.core.CameraSelector
import androidx.camera.core.ImageAnalysis
import androidx.camera.core.ImageCapture
import androidx.camera.core.ImageCaptureException
import androidx.camera.core.ImageProxy
import androidx.camera.core.Preview
import androidx.camera.core.UseCase
import androidx.camera.core.resolutionselector.ResolutionSelector
import androidx.camera.core.resolutionselector.ResolutionStrategy
import androidx.camera.lifecycle.ProcessCameraProvider
import androidx.camera.view.PreviewView
import androidx.compose.animation.animateColorAsState
import androidx.compose.animation.core.tween
import androidx.compose.foundation.Canvas
import androidx.compose.foundation.Image
import androidx.compose.foundation.background
import androidx.compose.foundation.border
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.BoxWithConstraints
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.Spacer
import androidx.compose.foundation.layout.aspectRatio
import androidx.compose.foundation.layout.fillMaxHeight
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.height
import androidx.compose.foundation.layout.heightIn
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.width
import androidx.compose.foundation.layout.widthIn
import androidx.compose.foundation.lazy.LazyColumn
import androidx.compose.foundation.lazy.items
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.material3.LinearProgressIndicator
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.Text
import androidx.compose.runtime.Composable
import androidx.compose.runtime.DisposableEffect
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableIntStateOf
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.rememberUpdatedState
import androidx.compose.runtime.saveable.rememberSaveable
import androidx.compose.runtime.setValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.clip
import androidx.compose.ui.geometry.Offset
import androidx.compose.ui.geometry.Rect
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.graphics.StrokeCap
import androidx.compose.ui.graphics.asImageBitmap
import androidx.compose.ui.graphics.drawscope.DrawScope
import androidx.compose.ui.layout.ContentScale
import androidx.compose.ui.platform.LocalContext
import androidx.compose.ui.platform.LocalView
import androidx.compose.ui.res.stringResource
import androidx.compose.ui.text.font.FontFamily
import androidx.compose.ui.text.style.TextAlign
import androidx.compose.ui.text.style.TextOverflow
import androidx.compose.ui.unit.dp
import androidx.compose.ui.viewinterop.AndroidView
import androidx.core.content.ContextCompat
import androidx.lifecycle.Lifecycle
import androidx.lifecycle.LifecycleEventObserver
import androidx.lifecycle.LifecycleOwner
import androidx.lifecycle.compose.LocalLifecycleOwner
import io.github.takosasidev.deskslate.scan.BarcodeReader
import io.github.takosasidev.deskslate.scan.Decoded
import io.github.takosasidev.deskslate.scan.Luma
import io.github.takosasidev.deskslate.scan.ScanDedup
import io.github.takosasidev.deskslate.scan.buzz
import io.github.takosasidev.deskslate.scan.findActivity
import io.github.takosasidev.deskslate.scan.formatLabel
import io.github.takosasidev.deskslate.scan.openAppSettings
import io.github.takosasidev.deskslate.scan.previewBitmap
import io.github.takosasidev.deskslate.scan.recentHistory
import io.github.takosasidev.deskslate.scan.shrinkJpeg
import java.util.concurrent.Executor
import java.util.concurrent.Executors
import kotlin.concurrent.thread
import kotlinx.coroutines.delay
import androidx.compose.ui.geometry.Size as Box2

private enum class ScanMode { BARCODE, PHOTO }

/** 写真の鍵の置き方: 文の横、文の下に横並び(狭い縦向き)、文の下に縦積み(横向きの右の柱)。 */
private enum class Keys { BESIDE, BELOW, STACKED }

/** これより狭い縦向きは、鍵を文の下に。横向きの右の柱の幅。 */
private val NARROW = 480.dp
private val SIDE = 208.dp

/** 読めた時に四隅を光らせる長さ。 */
private const val FLASH_MS = 450L

/**
 * @param photoMode 「写真」を選んでいる間は真、「バーコード」は偽。
 * @param shot 撮って確かめている写真(送り終わるまで Connector が持つ。タブが替わっても、送りに失敗しても残る)。
 * @param live つながっている間だけ真。偽の間はカメラを閉じる。
 * @param enabled 非常停止の間や機能がオフの間は偽(読んでも送らない。画面は薄く)。
 * @param onScanned 読めた文字(同じ内容は 2 秒の間は呼ばない・50 ms 震えるのはこの部品の中)。format は §9.3 の ScanText の format(EAN_13 など ZXing の名前)。
 * @param onShot 撮った写真(長辺 2560 以下・品質 85 の JPEG)。null は「撮り直す」。
 */
@Composable
fun ScanTab(
    photoMode: Boolean,
    history: List<ScanHistoryItem>,
    photo: PhotoUiState?,
    shot: Shot?,
    live: Boolean,
    enabled: Boolean,
    onScanned: (format: String, text: String) -> Unit,
    onShot: (Shot?) -> Unit,
    onSend: () -> Unit,
    modifier: Modifier = Modifier,
) {
    val context = LocalContext.current
    val owner = LocalLifecycleOwner.current
    var granted by remember { mutableStateOf(hasCamera(context)) }
    // 断られた回数。2 回(または「今後は表示しない」)で、端末の設定へ案内する
    var denials by rememberSaveable { mutableIntStateOf(0) }
    val ask = rememberLauncherForActivityResult(ActivityResultContracts.RequestPermission()) { ok ->
        granted = ok
        if (!ok) {
            denials++
            val again = context.findActivity()?.shouldShowRequestPermissionRationale(Manifest.permission.CAMERA) ?: false
            if (!again) denials = maxOf(denials, 2)
        }
    }
    // 端末の設定で許可して戻ってきた時に見直す
    DisposableEffect(owner) {
        val observer = LifecycleEventObserver { _, e -> if (e == Lifecycle.Event.ON_RESUME) granted = hasCamera(context) }
        owner.lifecycle.addObserver(observer)
        onDispose { owner.lifecycle.removeObserver(observer) }
    }

    if (!granted) {
        PermissionCard(toSettings = denials >= 2, modifier = modifier) {
            if (denials >= 2) openAppSettings(context) else ask.launch(Manifest.permission.CAMERA)
        }
        return
    }

    val mode = if (photoMode) ScanMode.PHOTO else ScanMode.BARCODE
    var capturing by remember { mutableStateOf(false) }
    var captureFailed by remember(mode) { mutableStateOf(false) }
    var cameraFailed by remember { mutableStateOf(false) }
    var hits by remember { mutableIntStateOf(0) }
    val capture = remember { mutableStateOf<ImageCapture?>(null) }
    val dedup = remember { ScanDedup() }
    val main = remember { Handler(Looper.getMainLooper()) }
    val view = LocalView.current
    // 解析のスレッドと非同期の戻りからは、いつも今の値を読む
    val current by rememberUpdatedState(enabled)
    val shooting by rememberUpdatedState(photoMode)
    val failed by rememberUpdatedState { captureFailed = true }
    val scanned by rememberUpdatedState(onScanned)
    val taken by rememberUpdatedState(onShot)

    fun onRead(d: Decoded) {
        if (!current || !dedup.accept(d.text, SystemClock.elapsedRealtime())) return
        buzz(context)
        hits++
        scanned(d.format, d.text)
    }

    fun take() {
        val c = capture.value ?: return
        if (capturing || !current) return
        capturing = true
        captureFailed = false
        // Activity は回転で作り直さない(configChanges)ので、撮る直前に今の向きを入れ直す
        c.targetRotation = view.display?.rotation ?: Surface.ROTATION_0
        c.takePicture(ContextCompat.getMainExecutor(context), object : ImageCapture.OnImageCapturedCallback() {
            override fun onCaptureSuccess(image: ImageProxy) {
                val raw: ByteArray
                val rotation: Int
                try {
                    val buf = image.planes[0].buffer
                    raw = ByteArray(buf.remaining()).also { buf.get(it) }
                    rotation = image.imageInfo.rotationDegrees
                } finally {
                    image.close()
                }
                thread(name = "DeskSlatePhoto") {
                    // OutOfMemoryError も受ける(大きい写真を Bitmap にするので)
                    val jpeg = runCatching { shrinkJpeg(raw, rotation) }.getOrNull()
                    val thumb = jpeg?.let { runCatching { previewBitmap(it) }.getOrNull() }
                    main.post {
                        capturing = false
                        // 撮っている間に「バーコード」へ替えていたら捨てる
                        if (!shooting) return@post
                        if (jpeg != null && thumb != null) taken(Shot(jpeg, thumb)) else failed()
                    }
                }
            }

            override fun onError(exception: ImageCaptureException) {
                AppLog.w("写真を撮れない: ${exception.imageCaptureError}")
                capturing = false
                failed()
            }
        })
    }

    val camera: @Composable (Modifier) -> Unit = { m ->
        CameraFrame(
            mode, live, owner, shot?.thumb?.takeIf { mode == ScanMode.PHOTO }, cameraFailed, hits, { current }, main,
            onRead = ::onRead, onCapture = { capture.value = it }, onFailed = { cameraFailed = it }, modifier = m,
        )
    }
    // 写真は 1 枚ずつ(PhotoUiState が 1 枚の形)。送っている間は次を送らない
    val sending = photo?.state == ScanState.SENDING
    val controls: @Composable (Keys) -> Unit = { keys ->
        Controls(
            keys, mode, enabled, photo, shot != null, ready = capture.value != null, capturing, captureFailed, sending,
            onTake = ::take,
            onRetake = { onShot(null) },
            onSend = onSend,
        )
    }

    BoxWithConstraints(modifier) {
        val tall = maxWidth < maxHeight
        val narrow = maxWidth < NARROW
        if (photoMode) {
            // 写真は、写る範囲(4:3)のままの形で大きく見せる(枠の形が違うと、端が切れて見える)。バーコードの履歴は出さない
            if (tall) {
                Column(Modifier.fillMaxSize(), verticalArrangement = Arrangement.spacedBy(12.dp)) {
                    Box(Modifier.fillMaxWidth().weight(1f), contentAlignment = Alignment.Center) { camera(Modifier.aspectRatio(3f / 4f)) }
                    controls(if (narrow) Keys.BELOW else Keys.BESIDE)
                }
            } else {
                Row(Modifier.fillMaxSize(), Arrangement.spacedBy(16.dp), Alignment.CenterVertically) {
                    Box(Modifier.weight(1f).fillMaxHeight(), contentAlignment = Alignment.Center) { camera(Modifier.aspectRatio(4f / 3f)) }
                    Box(Modifier.width(SIDE)) { controls(Keys.STACKED) }
                }
            }
        } else if (tall) {
            Column(Modifier.fillMaxSize(), verticalArrangement = Arrangement.spacedBy(12.dp)) {
                camera(Modifier.fillMaxWidth().weight(1.4f))
                controls(Keys.BESIDE)
                HistoryPanel(history, Modifier.fillMaxWidth().weight(1f))
            }
        } else {
            Row(Modifier.fillMaxSize(), horizontalArrangement = Arrangement.spacedBy(12.dp)) {
                Column(Modifier.weight(1.8f).fillMaxHeight(), verticalArrangement = Arrangement.spacedBy(8.dp)) {
                    camera(Modifier.fillMaxWidth().weight(1f))
                    controls(Keys.BESIDE)
                }
                HistoryPanel(history, Modifier.weight(1f).fillMaxHeight())
            }
        }
    }
}

private fun hasCamera(context: Context) =
    ContextCompat.checkSelfPermission(context, Manifest.permission.CAMERA) == PackageManager.PERMISSION_GRANTED

// ---- カメラ ----

/**
 * カメラの面。[mode] ごとに use case を付け直す(バーコード: 映像 + 解析、写真: 映像 + 撮影。写真の間はバーコードを読まない)。
 * 外れる時(タブを離れた・モードを変えた)に必ず unbind する。開く処理は非同期なので、外れた後に届いた分は bind しない。
 */
@Composable
private fun CameraFrame(
    mode: ScanMode,
    live: Boolean,
    owner: LifecycleOwner,
    thumb: Bitmap?,
    failed: Boolean,
    hits: Int,
    readEnabled: () -> Boolean,
    main: Handler,
    onRead: (Decoded) -> Unit,
    onCapture: (ImageCapture?) -> Unit,
    onFailed: (Boolean) -> Unit,
    modifier: Modifier,
) {
    val context = LocalContext.current
    // 縦横で置き場所が変わると作り直す(1 つの View を 2 つの親に付け替えない)。外れる時の unbind で古い物は離れる
    val previewView = remember {
        // TextureView で描く(SurfaceView だとタブの切り替えと非常停止の薄くする alpha・角の丸めが効かない)
        PreviewView(context).apply {
            implementationMode = PreviewView.ImplementationMode.COMPATIBLE
            scaleType = PreviewView.ScaleType.FILL_CENTER
        }
    }
    val read by rememberUpdatedState(onRead)
    val canRead by rememberUpdatedState(readEnabled)
    DisposableEffect(mode, live, owner) {
        if (!live) return@DisposableEffect onDispose {}
        var disposed = false
        var provider: ProcessCameraProvider? = null
        val useCases = mutableListOf<UseCase>()
        val executor = Executors.newSingleThreadExecutor()
        val future = ProcessCameraProvider.getInstance(context)
        future.addListener({
            if (disposed) return@addListener
            try {
                val p = future.get()
                provider = p
                val preview = Preview.Builder().build().also { it.setSurfaceProvider(previewView.surfaceProvider) }
                useCases += preview
                if (mode == ScanMode.BARCODE) {
                    useCases += barcodeAnalysis(executor, { canRead() }) { d -> main.post { if (!disposed) read(d) } }
                } else {
                    val c = ImageCapture.Builder()
                        .setCaptureMode(ImageCapture.CAPTURE_MODE_MINIMIZE_LATENCY)
                        .setResolutionSelector(closest(Size(2560, 1920)))
                        .build()
                    useCases += c
                    onCapture(c)
                }
                val back = CameraSelector.DEFAULT_BACK_CAMERA
                p.bindToLifecycle(owner, if (p.hasCamera(back)) back else CameraSelector.DEFAULT_FRONT_CAMERA, *useCases.toTypedArray())
                onFailed(false)
            } catch (e: Exception) {
                AppLog.w("カメラを開けない: ${e.javaClass.simpleName}")
                onCapture(null)
                onFailed(true)
            }
        }, ContextCompat.getMainExecutor(context))
        onDispose {
            disposed = true
            onCapture(null)
            useCases.filterIsInstance<ImageAnalysis>().forEach { it.clearAnalyzer() }
            provider?.unbind(*useCases.toTypedArray())
            executor.shutdown()
        }
    }

    // 読めた時だけ四隅を青緑に光らせる(状態の切り替わり。常に動く物は置かない)
    var flashing by remember { mutableStateOf(false) }
    LaunchedEffect(hits) {
        if (hits == 0) return@LaunchedEffect
        flashing = true
        delay(FLASH_MS)
        flashing = false
    }
    val mark by animateColorAsState(if (flashing) Palette.Accent else Palette.Text.copy(alpha = 0.85f), tween(120), label = "finder")

    val shape = MaterialTheme.shapes.large
    Box(modifier.clip(shape).background(Color.Black).border(1.dp, Palette.Border, shape), contentAlignment = Alignment.Center) {
        AndroidView(factory = { previewView }, modifier = Modifier.fillMaxSize())
        Canvas(Modifier.fillMaxSize()) {
            if (mode == ScanMode.BARCODE) barcodeFinder(mark, flashing) else photoFinder()
        }
        if (thumb != null) {
            Image(
                thumb.asImageBitmap(), contentDescription = null, contentScale = ContentScale.Fit,
                modifier = Modifier.fillMaxSize().background(Palette.Bg),
            )
        }
        if (failed) {
            Column(
                Modifier.fillMaxSize().background(Palette.Bg),
                horizontalAlignment = Alignment.CenterHorizontally, verticalArrangement = Arrangement.spacedBy(16.dp, Alignment.CenterVertically),
            ) {
                GlyphBadge(if (mode == ScanMode.PHOTO) Glyphs.Camera else Glyphs.Scan, Palette.Warning)
                Text(stringResource(R.string.scan_camera_failed), style = MaterialTheme.typography.bodyLarge, color = Palette.Warning)
            }
        }
    }
}

private fun closest(size: Size) = ResolutionSelector.Builder()
    .setResolutionStrategy(ResolutionStrategy(size, ResolutionStrategy.FALLBACK_RULE_CLOSEST_HIGHER_THEN_LOWER))
    .build()

/** 解析: Y 面を詰め直して 8 形式を読む(probe と同じ読み方)。[readEnabled] が偽の間は読まない。必ず close する。 */
private fun barcodeAnalysis(executor: Executor, readEnabled: () -> Boolean, onDecoded: (Decoded) -> Unit): ImageAnalysis {
    val reader = BarcodeReader()
    val analysis = ImageAnalysis.Builder()
        .setResolutionSelector(closest(Size(1280, 720)))
        .setOutputImageFormat(ImageAnalysis.OUTPUT_IMAGE_FORMAT_YUV_420_888)
        .setBackpressureStrategy(ImageAnalysis.STRATEGY_KEEP_ONLY_LATEST)
        .build()
    analysis.setAnalyzer(executor) { image ->
        try {
            if (readEnabled()) {
                val plane = image.planes[0]
                val y = Luma.packY(plane.buffer, image.width, image.height, plane.rowStride)
                reader.decode(y, image.width, image.height)?.let(onDecoded)
            }
        } catch (e: Exception) {
            AppLog.w("解析で例外: ${e.javaClass.simpleName}")
        } finally {
            image.close()
        }
    }
    return analysis
}

/** バーコードの枠: 外を少し暗くし、横長の枠の四隅と真ん中の細い線。読めた瞬間は枠の中をうっすら塗る。 */
private fun DrawScope.barcodeFinder(mark: Color, flashing: Boolean) {
    val w = size.width * 0.72f
    val h = minOf(size.height * 0.46f, w * 0.62f)
    val box = Rect(Offset((size.width - w) / 2, (size.height - h) / 2), Box2(w, h))
    val scrim = Color.Black.copy(alpha = 0.38f)
    drawRect(scrim, Offset.Zero, Box2(size.width, box.top))
    drawRect(scrim, Offset(0f, box.bottom), Box2(size.width, size.height - box.bottom))
    drawRect(scrim, Offset(0f, box.top), Box2(box.left, h))
    drawRect(scrim, Offset(box.right, box.top), Box2(size.width - box.right, h))
    if (flashing) drawRect(Palette.Accent.copy(alpha = 0.12f), box.topLeft, box.size)
    corners(box, mark, 32.dp.toPx(), 4.dp.toPx())
    val inset = 24.dp.toPx()
    drawLine(Palette.Accent.copy(alpha = 0.55f), Offset(box.left + inset, box.center.y), Offset(box.right - inset, box.center.y), 1.5.dp.toPx())
}

/** 写真の枠: 映像の四隅のかぎ括弧だけ(映像を隠さない)。 */
private fun DrawScope.photoFinder() {
    val inset = 20.dp.toPx()
    corners(Rect(inset, inset, size.width - inset, size.height - inset), Palette.Text.copy(alpha = 0.8f), 36.dp.toPx(), 3.dp.toPx())
}

private fun DrawScope.corners(r: Rect, color: Color, length: Float, stroke: Float) {
    listOf(
        Triple(r.topLeft, 1f, 1f), Triple(r.topRight, -1f, 1f),
        Triple(r.bottomLeft, 1f, -1f), Triple(r.bottomRight, -1f, -1f),
    ).forEach { (p, dx, dy) ->
        drawLine(color, p, p + Offset(length * dx, 0f), stroke, StrokeCap.Round)
        drawLine(color, p, p + Offset(0f, length * dy), stroke, StrokeCap.Round)
    }
}

// ---- 下の操作 ----

/** カメラの下の行。バーコード: 案内の文。写真: 写真の状態と「撮る」(カメラが開くまで押せない)、撮った後は「撮り直す」「送る」。 */
@Composable
private fun Controls(
    keys: Keys,
    mode: ScanMode,
    enabled: Boolean,
    photo: PhotoUiState?,
    hasShot: Boolean,
    ready: Boolean,
    capturing: Boolean,
    captureFailed: Boolean,
    sending: Boolean,
    onTake: () -> Unit,
    onRetake: () -> Unit,
    onSend: () -> Unit,
) {
    if (mode == ScanMode.BARCODE) {
        Row(Modifier.fillMaxWidth().heightIn(min = 64.dp), verticalAlignment = Alignment.CenterVertically) {
            StatusLine(
                if (enabled) Palette.Accent else Palette.TextMuted,
                stringResource(if (enabled) R.string.scan_hint else R.string.scan_hint_stopped), lit = enabled, ink = Palette.TextMuted,
            )
        }
        return
    }
    val status: @Composable () -> Unit = {
        when {
            capturing -> StatusLine(Palette.Connecting, stringResource(R.string.scan_capturing))
            captureFailed -> StatusLine(Palette.Warning, stringResource(R.string.scan_capture_failed))
            !enabled -> StatusLine(Palette.TextMuted, stringResource(R.string.result_stopped), lit = false)
            photo != null -> PhotoStatus(photo)
            else -> Text(
                stringResource(if (hasShot) R.string.scan_photo_confirm else R.string.scan_photo_hint),
                style = MaterialTheme.typography.bodyLarge, color = Palette.TextMuted,
            )
        }
    }
    val buttons: @Composable (Modifier) -> Unit = { m ->
        if (hasShot) {
            SecondaryButton(stringResource(R.string.scan_retake), modifier = m, icon = Glyphs.Retry, enabled = !sending, onClick = onRetake)
            PrimaryButton(stringResource(R.string.scan_send), modifier = m, icon = Glyphs.Arrow, enabled = enabled && !sending, onClick = onSend)
        } else {
            PrimaryButton(stringResource(R.string.scan_take), modifier = m, icon = Glyphs.icon("camera"), enabled = enabled && ready && !capturing, onClick = onTake)
        }
    }
    when (keys) {
        Keys.BESIDE -> Row(Modifier.fillMaxWidth().heightIn(min = 64.dp), Arrangement.spacedBy(12.dp), Alignment.CenterVertically) {
            Box(Modifier.weight(1f)) { status() }
            buttons(Modifier)
        }
        Keys.BELOW -> Column(Modifier.fillMaxWidth(), verticalArrangement = Arrangement.spacedBy(12.dp)) {
            Box(Modifier.heightIn(min = 56.dp), contentAlignment = Alignment.CenterStart) { status() }
            Row(horizontalArrangement = Arrangement.spacedBy(12.dp)) { buttons(Modifier.weight(1f)) }
        }
        Keys.STACKED -> Column(Modifier.fillMaxWidth(), verticalArrangement = Arrangement.spacedBy(16.dp)) {
            status()
            buttons(Modifier.fillMaxWidth())
        }
    }
}

@Composable
private fun StatusLine(color: Color, text: String, lit: Boolean = true, ink: Color = if (lit) color else Palette.TextMuted) {
    Row(verticalAlignment = Alignment.CenterVertically) {
        Lamp(color, lit = lit, diameter = 12.dp)
        Spacer(Modifier.width(12.dp))
        Text(text, style = MaterialTheme.typography.bodyLarge, color = ink, maxLines = 3, overflow = TextOverflow.Ellipsis)
    }
}

/** 写真の送信の進み具合と結果(画面設計書 §4.5)。 */
@Composable
private fun PhotoStatus(photo: PhotoUiState) {
    val p = photo.progress.coerceIn(0f, 1f)
    when (photo.state) {
        ScanState.SENDING -> Column(verticalArrangement = Arrangement.spacedBy(8.dp)) {
            StatusLine(Palette.Connecting, stringResource(R.string.scan_photo_sending, (p * 100).toInt()))
            LinearProgressIndicator(
                progress = { p },
                modifier = Modifier.fillMaxWidth().height(6.dp).clip(RoundedCornerShape(3.dp)),
                color = Palette.Accent, trackColor = Palette.SurfaceAlt, drawStopIndicator = {},
            )
        }
        ScanState.OK -> StatusLine(
            Palette.Accent,
            photo.fileName?.let { stringResource(R.string.scan_photo_saved, it) } ?: stringResource(R.string.scan_photo_saved_plain),
        )
        ScanState.FAILED, ScanState.UNSENT -> StatusLine(Palette.Warning, stringResource(photoReason(photo.reason)))
    }
}

@StringRes
private fun photoReason(reason: String?): Int = when (reason) {
    "too_large" -> R.string.scan_photo_too_large
    "not_jpeg", "hash_mismatch", "write_failed" -> R.string.scan_photo_write_failed
    "panic" -> R.string.result_stopped
    "disabled" -> R.string.result_disabled
    else -> R.string.scan_photo_send_failed
}

// ---- 履歴 ----

/** 履歴(新しい順に 20 件)。行は 灯・読んだ文字(等幅)と形式・結果の文。 */
@Composable
private fun HistoryPanel(history: List<ScanHistoryItem>, modifier: Modifier) {
    val rows = recentHistory(history)
    val shape = MaterialTheme.shapes.large
    Column(
        modifier.background(Palette.Surface, shape).border(1.dp, Palette.Border, shape).padding(vertical = 16.dp),
        verticalArrangement = Arrangement.spacedBy(8.dp),
    ) {
        SectionTitle(stringResource(R.string.scan_history), Modifier.padding(horizontal = 12.dp))
        if (rows.isEmpty()) {
            Box(Modifier.fillMaxWidth().weight(1f), contentAlignment = Alignment.Center) {
                Text(
                    stringResource(R.string.scan_history_empty), style = MaterialTheme.typography.bodyLarge, color = Palette.TextMuted,
                    textAlign = TextAlign.Center, modifier = Modifier.padding(horizontal = 24.dp),
                )
            }
        } else {
            LazyColumn(Modifier.fillMaxWidth().weight(1f)) {
                items(rows, key = { it.scanId }) { HistoryRow(it) }
            }
        }
    }
}

@Composable
private fun HistoryRow(item: ScanHistoryItem) {
    val (color, lit) = historyTone(item.state)
    Row(
        Modifier.fillMaxWidth().heightIn(min = 64.dp).padding(horizontal = 20.dp, vertical = 6.dp),
        verticalAlignment = Alignment.CenterVertically,
    ) {
        Lamp(color, lit = lit, diameter = 12.dp)
        Spacer(Modifier.width(14.dp))
        Column(Modifier.weight(1f)) {
            Text(
                item.text, style = MaterialTheme.typography.bodyLarge.copy(fontFamily = FontFamily.Monospace), color = Palette.Text,
                maxLines = 1, overflow = TextOverflow.Ellipsis,
            )
            Text(formatLabel(item.format), style = MaterialTheme.typography.bodyMedium.copy(fontFamily = FontFamily.Monospace), color = Palette.TextMuted)
        }
        Spacer(Modifier.width(12.dp))
        Text(
            stringResource(historyText(item)), style = MaterialTheme.typography.bodyMedium, color = if (lit) color else Palette.TextMuted,
            textAlign = TextAlign.End, maxLines = 2, modifier = Modifier.widthIn(max = 168.dp),
        )
    }
}

private fun historyTone(state: ScanState): Pair<Color, Boolean> = when (state) {
    ScanState.SENDING -> Palette.Connecting to true
    ScanState.OK -> Palette.Accent to true
    ScanState.FAILED -> Palette.Warning to true
    ScanState.UNSENT -> Palette.TextMuted to false
}

/** 履歴の結果の文(画面設計書 §4.5)。ScanTab に渡し方(scanMode)が来ないので、成功は「送信済み」に寄せる。 */
@StringRes
private fun historyText(item: ScanHistoryItem): Int = when (item.state) {
    ScanState.SENDING -> R.string.scan_state_sending
    ScanState.OK -> R.string.scan_state_sent
    ScanState.UNSENT -> R.string.scan_state_unsent
    ScanState.FAILED -> when (item.reason) {
        "not_typable" -> R.string.scan_state_not_typable
        "too_long" -> R.string.scan_state_too_long
        "blocked_app" -> R.string.result_blocked_app
        "busy" -> R.string.result_busy // ボタンの文字やマルチを打っている途中
        "panic" -> R.string.result_stopped
        "disabled" -> R.string.result_disabled
        else -> R.string.scan_state_failed
    }
}

// ---- 権限 ----

/** カメラの権限が無いとき: 記号と文と「許可する」(2 回断られたら端末の設定へ)。 */
@Composable
private fun PermissionCard(toSettings: Boolean, modifier: Modifier, onClick: () -> Unit) {
    Box(modifier.fillMaxSize(), contentAlignment = Alignment.Center) {
        Column(
            Modifier.widthIn(max = 560.dp).padding(horizontal = 24.dp),
            horizontalAlignment = Alignment.CenterHorizontally, verticalArrangement = Arrangement.spacedBy(24.dp),
        ) {
            GlyphBadge(Glyphs.Scan, Palette.Accent, size = 80.dp)
            Text(
                stringResource(if (toSettings) R.string.scan_permission_settings else R.string.scan_permission),
                style = MaterialTheme.typography.bodyLarge, color = Palette.Text, textAlign = TextAlign.Center,
            )
            PrimaryButton(
                stringResource(if (toSettings) R.string.scan_open_settings else R.string.scan_permission_allow),
                icon = if (toSettings) Glyphs.Tune else null, onClick = onClick,
            )
        }
    }
}
