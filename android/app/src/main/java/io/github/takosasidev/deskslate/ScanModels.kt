// 読み取りのタブ(T4)の状態の型。Connector(送る側・結果を受ける側)と ScanScreen(カメラと画面)の間で共有する(Phase 5 の契約)。
// 中身の文字(text)は画面にだけ出し、ログに書かない(INV-11)。
package io.github.takosasidev.deskslate

import android.graphics.Bitmap

/** 撮って縮めた写真と、確かめの画面の小さな絵(メモリの中だけ。INV-11)。 */
class Shot(val jpeg: ByteArray, val thumb: Bitmap)

/** 履歴の 1 行(端末のメモリの中。直近 20 件。FR-23)。 */
data class ScanHistoryItem(
    val scanId: Long,
    val format: String,
    val text: String,
    val state: ScanState,
    /** 失敗のときの §9.3 の reason。 */
    val reason: String? = null,
)

enum class ScanState { SENDING, OK, FAILED, UNSENT }

/** 写真の送信の状態(1 枚ずつ)。 */
data class PhotoUiState(
    val photoId: Long,
    val state: ScanState,
    val reason: String? = null,
    /** 保存したファイル名(PhotoResult の fileName)。 */
    val fileName: String? = null,
    /** 送った割合 0.0〜1.0。 */
    val progress: Float = 0f,
)
