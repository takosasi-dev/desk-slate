// A5 設定のうち接続の部分(TabSpan の SettingsScreen から写した): PC の一覧(行からアドレスの手入力と解除)、自動でつなぐ、
// つながっている間は「切断」、画面いっぱいに使う、パネル・ミキサー・ダッシュボードの決まり、この端末の版。ホームとタブの上に重ねて出す(開いても接続は止めない)。
// 見た目は節ごとの入れ物(Panel)に行を並べる形。行は 64dp 以上で、行のどこを押しても動く。PC の行は開閉を 180ms で動かす。
package io.github.takosasidev.deskslate

import androidx.annotation.StringRes
import androidx.compose.animation.AnimatedVisibility
import androidx.compose.animation.animateColorAsState
import androidx.compose.animation.core.animateFloatAsState
import androidx.compose.animation.core.tween
import androidx.compose.animation.expandVertically
import androidx.compose.animation.fadeIn
import androidx.compose.animation.fadeOut
import androidx.compose.animation.shrinkVertically
import androidx.compose.foundation.background
import androidx.compose.foundation.clickable
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.Spacer
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.heightIn
import androidx.compose.foundation.layout.imePadding
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.layout.width
import androidx.compose.foundation.layout.widthIn
import androidx.compose.foundation.rememberScrollState
import androidx.compose.foundation.text.KeyboardOptions
import androidx.compose.foundation.verticalScroll
import androidx.compose.material3.AlertDialog
import androidx.compose.material3.HorizontalDivider
import androidx.compose.material3.Icon
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.OutlinedTextField
import androidx.compose.material3.OutlinedTextFieldDefaults
import androidx.compose.material3.Text
import androidx.compose.material3.TextButton
import androidx.compose.runtime.Composable
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.setValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.rotate
import androidx.compose.ui.res.stringResource
import androidx.compose.ui.text.font.FontFamily
import androidx.compose.ui.text.input.KeyboardType
import androidx.compose.ui.unit.dp
import io.github.takosasidev.deskslate.link.PROTOCOL_VERSION
import io.github.takosasidev.deskslate.link.PcEntry
import java.text.DateFormat
import java.util.Date

@Composable
fun SettingsScreen(ui: UiState, connector: Connector) {
    var openRow by remember { mutableStateOf<String?>(null) }
    var unpairing by remember { mutableStateOf<PcEntry?>(null) }

    Column(
        Modifier.fillMaxSize().background(MaterialTheme.colorScheme.background).screenPadding(ui.fullScreen).imePadding()
            .padding(horizontal = 32.dp, vertical = 8.dp),
    ) {
        ScreenHeader(stringResource(R.string.settings_title), R.string.btn_back, icon = Glyphs.Back) { connector.closeSettings() }
        Column(
            Modifier.fillMaxWidth().weight(1f).verticalScroll(rememberScrollState()),
            horizontalAlignment = Alignment.CenterHorizontally,
        ) {
            Column(
                Modifier.widthIn(max = 720.dp).fillMaxWidth().padding(vertical = 24.dp),
                verticalArrangement = Arrangement.spacedBy(24.dp),
            ) {
                Section(stringResource(R.string.settings_pcs)) {
                    if (ui.pcs.isEmpty()) {
                        Row(Modifier.padding(20.dp), verticalAlignment = Alignment.CenterVertically) {
                            GlyphTile(Glyphs.Monitor, tint = Palette.TextMuted)
                            Spacer(Modifier.width(16.dp))
                            Text(stringResource(R.string.settings_no_pc), style = MaterialTheme.typography.bodyLarge, color = Palette.TextMuted)
                        }
                    }
                    ui.pcs.forEachIndexed { i, pc ->
                        if (i > 0) HorizontalDivider(color = Palette.Border)
                        PcRow(pc, open = openRow == pc.pcInstanceId, connector, onToggle = {
                            openRow = if (openRow == pc.pcInstanceId) null else pc.pcInstanceId
                        }, onUnpair = { unpairing = pc })
                    }
                }
                Section(stringResource(R.string.settings_section_general)) {
                    SettingSwitch(R.string.settings_auto_connect, ui.autoConnect) { connector.setAutoConnect(it) }
                    HorizontalDivider(color = Palette.Border)
                    SettingSwitch(R.string.settings_wake_screen, ui.wakeScreen, supporting = stringResource(R.string.settings_wake_screen_note)) { connector.setWakeScreen(it) }
                    ui.connectedPc?.let { pc ->
                        HorizontalDivider(color = Palette.Border)
                        Row(
                            Modifier.fillMaxWidth().heightIn(min = 64.dp).padding(horizontal = 24.dp, vertical = 8.dp),
                            verticalAlignment = Alignment.CenterVertically,
                        ) {
                            Lamp(Palette.Connecting, lit = true, diameter = 12.dp)
                            Spacer(Modifier.width(16.dp))
                            Text(
                                stringResource(R.string.settings_connected_to, pc.pcName), style = MaterialTheme.typography.bodyLarge,
                                color = Palette.Text, modifier = Modifier.weight(1f),
                            )
                            Spacer(Modifier.width(16.dp))
                            SecondaryButton(stringResource(R.string.settings_disconnect), color = Palette.Danger, icon = Glyphs.Close) {
                                connector.cancel()
                                connector.closeSettings()
                            }
                        }
                    }
                }
                Section(stringResource(R.string.settings_section_screen)) {
                    SettingSwitch(R.string.settings_full_screen, ui.fullScreen, supporting = stringResource(R.string.settings_full_screen_note)) { connector.setFullScreen(it) }
                    HorizontalDivider(color = Palette.Border)
                    MinutesChoice(R.string.settings_dim, R.string.settings_dim_note, ui.dimAfterMin) { connector.setDimAfter(it) }
                    HorizontalDivider(color = Palette.Border)
                    MinutesChoice(R.string.settings_clock, R.string.settings_clock_note, ui.clockAfterMin) { connector.setClockAfter(it) }
                }
                Section(stringResource(R.string.settings_section_panel)) {
                    SettingSwitch(R.string.settings_auto_page, ui.autoPage) { connector.setAutoPage(it) }
                    HorizontalDivider(color = Palette.Border)
                    SettingSwitch(R.string.settings_vibrate, ui.vibrate) { connector.setVibrate(it) }
                    HorizontalDivider(color = Palette.Border)
                    SettingSwitch(R.string.settings_now_playing, ui.nowPlayingBand) { connector.setNowPlayingBand(it) }
                }
                Section(stringResource(R.string.settings_section_mixer)) {
                    SettingSwitch(R.string.settings_meters, ui.mixerMeters, supporting = stringResource(R.string.settings_meters_note)) { connector.setMixerMeters(it) }
                }
                Section(stringResource(R.string.settings_section_dash)) {
                    SettingSwitch(R.string.settings_auto_dash, ui.autoDash) { connector.setAutoDash(it) }
                }
                Section(stringResource(R.string.settings_section_about)) {
                    Column(
                        Modifier.fillMaxWidth().heightIn(min = 64.dp).padding(horizontal = 24.dp, vertical = 12.dp),
                        verticalArrangement = Arrangement.spacedBy(2.dp, Alignment.CenterVertically),
                    ) {
                        Text(stringResource(R.string.settings_version_title), style = MaterialTheme.typography.bodyLarge, color = Palette.Text)
                        Text(
                            monoArgs(R.string.settings_version, BuildConfig.VERSION_NAME, PROTOCOL_VERSION),
                            style = MaterialTheme.typography.bodyMedium, color = Palette.TextMuted,
                        )
                    }
                }
            }
        }
    }

    unpairing?.let { pc ->
        AlertDialog(
            onDismissRequest = { unpairing = null },
            containerColor = Palette.Surface,
            title = { Text(stringResource(R.string.settings_unpair_title)) },
            text = { Text(stringResource(R.string.settings_unpair_confirm, pc.pcName), style = MaterialTheme.typography.bodyLarge) },
            confirmButton = {
                TextButton(onClick = {
                    connector.unpair(pc.pcInstanceId)
                    unpairing = null
                    openRow = null
                }, modifier = Modifier.heightIn(min = 48.dp)) { Text(stringResource(R.string.settings_unpair), color = Palette.Danger) }
            },
            dismissButton = {
                TextButton(onClick = { unpairing = null }, modifier = Modifier.heightIn(min = 48.dp)) { Text(stringResource(R.string.btn_cancel)) }
            },
        )
    }
}

/** 触らないまま何分で行うか(暗くする・時計を出す)。 */
@Composable
private fun MinutesChoice(@StringRes title: Int, @StringRes note: Int, minutes: Int, onChange: (Int) -> Unit) {
    val steps = listOf(0, 1, 5, 15)
    Column(Modifier.fillMaxWidth().padding(horizontal = 24.dp, vertical = 12.dp), verticalArrangement = Arrangement.spacedBy(12.dp)) {
        Column {
            Text(stringResource(title), style = MaterialTheme.typography.bodyLarge, color = MaterialTheme.colorScheme.onSurface)
            Text(stringResource(note), style = MaterialTheme.typography.bodyMedium, color = Palette.TextMuted)
        }
        Row {
            Segments(steps.map { null to if (it == 0) stringResource(R.string.settings_dim_off) else stringResource(R.string.settings_dim_min, it) }, steps.indexOf(minutes)) { onChange(steps[it]) }
        }
    }
}

@Composable
private fun PcRow(pc: PcEntry, open: Boolean, connector: Connector, onToggle: () -> Unit, onUnpair: () -> Unit) {
    val bg by animateColorAsState(if (open) Palette.SurfaceAlt else Palette.Surface, tween(180), label = "rowBg")
    val turn by animateFloatAsState(if (open) 180f else 0f, tween(180), label = "chevron")
    Column(Modifier.fillMaxWidth().background(bg)) {
        // 行の頭: 押すと開閉する
        Row(
            Modifier.fillMaxWidth().heightIn(min = 72.dp).clickable(onClick = onToggle).padding(horizontal = 24.dp, vertical = 12.dp),
            verticalAlignment = Alignment.CenterVertically,
        ) {
            GlyphTile(Glyphs.Monitor)
            Spacer(Modifier.width(16.dp))
            Column(Modifier.weight(1f), verticalArrangement = Arrangement.spacedBy(2.dp)) {
                Text(pc.pcName, style = MaterialTheme.typography.titleMedium, color = Palette.Text)
                if (pc.pairedAt > 0) {
                    Text(
                        monoArgs(R.string.settings_paired_on, DateFormat.getDateInstance(DateFormat.MEDIUM).format(Date(pc.pairedAt))),
                        style = MaterialTheme.typography.bodyMedium, color = Palette.TextMuted,
                    )
                }
            }
            Spacer(Modifier.width(16.dp))
            Text(
                stringResource(if (open) R.string.btn_close else R.string.settings_pc_edit),
                style = MaterialTheme.typography.labelLarge, color = Palette.Accent,
            )
            Spacer(Modifier.width(8.dp))
            Icon(Glyphs.Down, contentDescription = null, tint = Palette.Accent, modifier = Modifier.size(20.dp).rotate(turn))
        }
        AnimatedVisibility(
            visible = open,
            enter = expandVertically(tween(180)) + fadeIn(tween(180)),
            exit = shrinkVertically(tween(160)) + fadeOut(tween(160)),
        ) {
            var text by remember(pc.pcInstanceId) { mutableStateOf(pc.manualHost.orEmpty()) }
            var error by remember(pc.pcInstanceId) { mutableStateOf(false) }
            Column(Modifier.padding(start = 24.dp, end = 24.dp, bottom = 16.dp), verticalArrangement = Arrangement.spacedBy(8.dp)) {
                Row(verticalAlignment = Alignment.Top, horizontalArrangement = Arrangement.spacedBy(16.dp)) {
                    OutlinedTextField(
                        value = text,
                        onValueChange = {
                            text = it
                            error = false
                        },
                        label = { Text(stringResource(R.string.settings_manual_address)) },
                        placeholder = { Text("192.168.1.10") },
                        isError = error,
                        supportingText = if (error) ({ Text(stringResource(R.string.settings_address_invalid)) }) else null,
                        singleLine = true,
                        textStyle = MaterialTheme.typography.bodyLarge.copy(fontFamily = FontFamily.Monospace),
                        keyboardOptions = KeyboardOptions(keyboardType = KeyboardType.Uri),
                        // 開いた行の地(SurfaceAlt)の上でも欄が見えるよう、地を Bg、枠を TextMuted にする
                        colors = OutlinedTextFieldDefaults.colors(
                            focusedContainerColor = Palette.Bg,
                            unfocusedContainerColor = Palette.Bg,
                            errorContainerColor = Palette.Bg,
                            unfocusedBorderColor = Palette.TextMuted,
                        ),
                        modifier = Modifier.weight(1f),
                    )
                    // 入力欄(56dp)の高さにそろえる
                    PrimaryButton(stringResource(R.string.btn_save), modifier = Modifier.padding(top = 8.dp)) {
                        error = !connector.setManualHost(pc.pcInstanceId, text)
                    }
                }
                SecondaryButton(stringResource(R.string.settings_unpair), color = Palette.Danger, icon = Glyphs.Close, onClick = onUnpair)
            }
        }
    }
}
