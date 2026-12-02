// 読み取りのタブの端末に頼る小物: 撮った JPEG を回して縮めて付け直す(D-15)、確かめの画面の小さな絵、50 ms の振動、
// Activity の取り出しとアプリの設定の画面。重い処理(shrinkJpeg)は main の外で呼ぶ。
package io.github.takosasidev.deskslate.scan

import android.app.Activity
import android.content.Context
import android.content.ContextWrapper
import android.content.Intent
import android.graphics.Bitmap
import android.graphics.BitmapFactory
import android.graphics.Matrix
import android.net.Uri
import android.os.Build
import android.os.VibrationEffect
import android.os.Vibrator
import android.provider.Settings
import java.io.ByteArrayOutputStream

/** 撮った JPEG を、画素ごと [rotationDegrees] 回し(付け直すと EXIF の向きが消えるため)、長辺 2560 以下・品質 85 にする。読めなければ null。 */
fun shrinkJpeg(jpeg: ByteArray, rotationDegrees: Int): ByteArray? {
    val bounds = BitmapFactory.Options().apply { inJustDecodeBounds = true }
    BitmapFactory.decodeByteArray(jpeg, 0, jpeg.size, bounds)
    if (bounds.outWidth <= 0 || bounds.outHeight <= 0) return null
    val opts = BitmapFactory.Options().apply { inSampleSize = PhotoSize.sampleSize(bounds.outWidth, bounds.outHeight) }
    val src = BitmapFactory.decodeByteArray(jpeg, 0, jpeg.size, opts) ?: return null
    val (w, h) = PhotoSize.target(src.width, src.height)
    val m = Matrix().apply {
        postScale(w.toFloat() / src.width, h.toFloat() / src.height)
        postRotate(rotationDegrees.toFloat())
    }
    val out = Bitmap.createBitmap(src, 0, 0, src.width, src.height, m, true)
    if (out !== src) src.recycle()
    return ByteArrayOutputStream(jpeg.size / 2).use { s ->
        out.compress(Bitmap.CompressFormat.JPEG, PhotoSize.QUALITY, s)
        out.recycle()
        s.toByteArray()
    }
}

/** 確かめの画面に出す小さな絵(長辺 640 前後まで間引く)。 */
fun previewBitmap(jpeg: ByteArray): Bitmap? {
    val bounds = BitmapFactory.Options().apply { inJustDecodeBounds = true }
    BitmapFactory.decodeByteArray(jpeg, 0, jpeg.size, bounds)
    val opts = BitmapFactory.Options().apply { inSampleSize = PhotoSize.sampleSize(bounds.outWidth, bounds.outHeight, 640) }
    return BitmapFactory.decodeByteArray(jpeg, 0, jpeg.size, opts)
}

/** 読めた時の短い振動(FR-23 の 50 ms)。API 26 より前は古い呼び方。 */
fun buzz(context: Context, ms: Long = 50) {
    val v = context.getSystemService(Vibrator::class.java) ?: return
    if (!v.hasVibrator()) return
    if (Build.VERSION.SDK_INT >= Build.VERSION_CODES.O) {
        v.vibrate(VibrationEffect.createOneShot(ms, VibrationEffect.DEFAULT_AMPLITUDE))
    } else {
        @Suppress("DEPRECATION")
        v.vibrate(ms)
    }
}

tailrec fun Context.findActivity(): Activity? = when (this) {
    is Activity -> this
    is ContextWrapper -> baseContext.findActivity()
    else -> null
}

/** このアプリの設定の画面(権限を端末の設定から許可してもらう)。 */
fun openAppSettings(context: Context) {
    val intent = Intent(Settings.ACTION_APPLICATION_DETAILS_SETTINGS, Uri.fromParts("package", context.packageName, null))
        .addFlags(Intent.FLAG_ACTIVITY_NEW_TASK)
    context.startActivity(intent)
}
