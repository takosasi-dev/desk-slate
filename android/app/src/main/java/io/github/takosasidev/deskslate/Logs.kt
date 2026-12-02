// 端末のログの口(Logcat のタグ "DeskSlate")。ファイルへの記録と共有(FR-31、TabSpan の FR-28)は Phase 8 で足す。
// トークン・指紋・打った文字などの中身を書かない(呼ぶ側の決まり)。
package io.github.takosasidev.deskslate

import android.util.Log

object AppLog {
    private const val TAG = "DeskSlate"

    fun i(message: String) {
        Log.i(TAG, message)
    }

    fun w(message: String) {
        Log.w(TAG, message)
    }
}
