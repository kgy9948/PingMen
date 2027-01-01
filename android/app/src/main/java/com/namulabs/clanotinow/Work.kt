package com.namulabs.clanotinow

import android.app.AlarmManager
import android.app.PendingIntent
import android.content.BroadcastReceiver
import android.content.Context
import android.content.Intent
import android.content.SharedPreferences
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.setValue
import androidx.core.app.NotificationManagerCompat
import org.json.JSONArray
import org.json.JSONObject
import java.text.SimpleDateFormat
import java.util.Calendar
import java.util.Date
import java.util.Locale

/**
 * PC 가 꺼져도 폰이 혼자 하는 일들:
 *  - 지금 하는 일: 일하는 세션과 시작 시각. 정한 시간이 지나도록 끝났다는 소식이 없으면 알림 (PC 가 꺼졌거나 멈춰도 알 수 있음)
 *  - 하루 정리: PC 가 알림마다 실어 보내는 그날 합계를 모아 두었다가 정한 시각에 한 번
 *  - 조용한 묶음: 방해 금지 시간의 알림을 하나로 모으고, 끝나는 시각에 한 번만 알림
 * 쓰지 않으면 알람도 걸지 않는다.
 */
object Work {
    data class Item(val id: String, val title: String, val project: String, val at: Long, val est: Int, val est2: Int) {
        val key get() = "$id:$at"
    }
    private lateinit var p: SharedPreferences

    var items by mutableStateOf<List<Item>>(emptyList()); private set
    /** 소식이 끊기면 알림: 시작하고 이만큼(분) 지나면. 0 = 끔 */
    var silence by mutableStateOf(0); private set
    /** 날짜 → 그날 합계 (최근 31일) */
    var days by mutableStateOf<Map<String, JSONObject>>(emptyMap()); private set
    var daily by mutableStateOf(false); private set
    var dailyAt by mutableStateOf(22 * 60); private set
    var bundleOn by mutableStateOf(false); private set

    fun init(ctx: Context) {
        p = ctx.getSharedPreferences("work", Context.MODE_PRIVATE)
        items = parse(runCatching { JSONArray(p.getString("live", "[]")) }.getOrNull(), 0)
        silence = p.getInt("silence", 0); daily = p.getBoolean("daily", false); dailyAt = p.getInt("dailyAt", 22 * 60)
        // 방해 금지 시간을 이미 쓰던 사람은 하던 대로 (알림이 하나씩), 새로 켜는 사람은 묶음으로
        if (!p.contains("bundle")) p.edit().putBoolean("bundle", !Store.quiet).apply()
        bundleOn = p.getBoolean("bundle", true)
        days = runCatching { JSONObject(p.getString("days", "{}")!!).let { j -> j.keys().asSequence().associateWith { j.getJSONObject(it) } } }.getOrDefault(emptyMap())
    }

    private fun parse(a: JSONArray?, skew: Long): List<Item> = (0 until minOf(a?.length() ?: 0, 8)).mapNotNull { a!!.optJSONObject(it) }.map {
        Item(it.optString("id").take(20), Guard.clean(it.optString("s")).take(60), Guard.clean(it.optString("p")).take(40), it.optLong("at") + skew, it.optInt("est"), it.optInt("est2"))
    }.filter { it.at > 0 }

    /** PC 가 보낸 목록으로 통째로 바꿈. sent = PC 가 보낸 시각, server = 중계 서버가 받은 시각 (둘의 차이 = PC 시계가 틀린 만큼) */
    fun live(ctx: Context, a: JSONArray, sent: Long, server: Long) {
        if (sent <= p.getLong("liveSent", 0)) return   // 순서가 뒤바뀐 옛 목록
        val skew = if (server > 0) (server - sent).let { if (it in -120_000..120_000) 0 else it } else 0
        items = parse(a, skew)
        p.edit().putLong("liveSent", sent).putString("live", JSONArray(items.map { JSONObject().put("id", it.id).put("s", it.title).put("p", it.project).put("at", it.at).put("est", it.est).put("est2", it.est2) }).toString()).apply()
        for (k in told()) if (items.none { it.key == k }) NotificationManagerCompat.from(ctx).cancel(k.hashCode())   // 소식이 왔으니 걷음
        p.edit().putString("told", told().filter { k -> items.any { it.key == k } }.joinToString(",")).apply()
        schedule(ctx)
    }
    /** 연결을 끊었거나 다른 PC 로 바꿨을 때 */
    fun forget(ctx: Context) { items = emptyList(); p.edit().remove("live").remove("liveSent").remove("told").apply(); schedule(ctx) }

    private fun told() = (p.getString("told", "") ?: "").split(',').filter { it.isNotEmpty() }

    fun saveSilence(ctx: Context, min: Int) { silence = min; p.edit().putInt("silence", min).apply(); schedule(ctx) }
    fun saveDaily(ctx: Context, on: Boolean = daily, at: Int = dailyAt) { daily = on; dailyAt = at; p.edit().putBoolean("daily", on).putInt("dailyAt", at).apply(); schedule(ctx) }
    fun saveBundle(on: Boolean) { bundleOn = on; p.edit().putBoolean("bundle", on).apply() }

    fun day(d: JSONObject) {
        val k = d.optString("d"); if (!Regex("\\d{4}-\\d{2}-\\d{2}").matches(k)) return
        if ((days[k]?.optInt("n") ?: 0) > d.optInt("n")) return   // 늦게 온 옛 합계
        days = (days + (k to d)).toSortedMap().entries.toList().takeLast(31).associate { it.key to it.value }
        p.edit().putString("days", JSONObject(days as Map<*, *>).toString()).apply()
    }
    fun dayKey(back: Int = 0): String = SimpleDateFormat("yyyy-MM-dd", Locale.ROOT).format(Calendar.getInstance().apply { add(Calendar.DAY_OF_YEAR, -back) }.time)

    // ── 글 ──
    fun dur(sec: Long): String = if (sec >= 3600) Store.s(R.string.dur_hm, (sec / 3600).toInt(), (sec % 3600 / 60).toInt()) else Store.s(R.string.dur_m, maxOf(1, (sec / 60).toInt()))
    fun since(at: Long, now: Long = System.currentTimeMillis()): String = ((now - at) / 1000).let { if (it < 60) Store.s(R.string.live_new) else Store.s(R.string.live_for, dur(it)) }
    fun dayLine(d: JSONObject): String = Store.s(R.string.day_line, d.optInt("n"), dur(d.optLong("sec")), d.optInt("files"), d.optInt("cmds"))
    fun dayTop(d: JSONObject): List<String> { val a = d.optJSONArray("top") ?: return emptyList()
        return (0 until a.length()).mapNotNull { a.optJSONObject(it) }.map { Guard.clean(it.optString("p")) + "  " + dur(it.optLong("sec")) } }

    // ── 알람 ──
    private fun pi(ctx: Context, what: String, code: Int) = PendingIntent.getBroadcast(ctx, code, Intent(ctx, WorkReceiver::class.java).putExtra("what", what), PendingIntent.FLAG_IMMUTABLE or PendingIntent.FLAG_UPDATE_CURRENT)
    private fun set(ctx: Context, what: String, code: Int, at: Long?) {
        val am = ctx.getSystemService(AlarmManager::class.java); val i = pi(ctx, what, code); am.cancel(i)
        if (at != null) am.setAndAllowWhileIdle(AlarmManager.RTC_WAKEUP, maxOf(at, System.currentTimeMillis() + 1000), i)
    }
    private fun next(min: Int): Long = Calendar.getInstance().apply { set(Calendar.HOUR_OF_DAY, min / 60); set(Calendar.MINUTE, min % 60); set(Calendar.SECOND, 0); set(Calendar.MILLISECOND, 0); if (timeInMillis <= System.currentTimeMillis()) add(Calendar.DAY_OF_YEAR, 1) }.timeInMillis
    private fun due(i: Item) = i.at + silence * 60_000L

    fun schedule(ctx: Context) {
        val t = told()
        set(ctx, "silence", 21, if (silence <= 0) null else items.filter { it.key !in t }.minOfOrNull(::due))
        set(ctx, "day", 22, if (daily) next(dailyAt) else null)
        set(ctx, "bundle", 23, if (bundle().length() > 0) next(Store.quietTo) else null)
    }

    /** 정한 시간이 지나도록 끝났다는 소식이 없는 세션마다 한 번 */
    fun checkSilence(ctx: Context) {
        val now = System.currentTimeMillis(); val t = told()
        for (i in items) {
            if (silence <= 0 || i.key in t || now < due(i) - 2000) continue
            val why = when {
                !Store.connected -> Store.s(R.string.silence_offline)
                (Store.usage?.optJSONObject("five")?.let { it.optDouble("pct") >= 100 && it.optLong("reset") * 1000 > now } ?: false) -> Store.s(R.string.silence_limit, ResetAlarm.fmt(Store.usage!!.getJSONObject("five").optLong("reset")))
                else -> Store.s(R.string.silence_maybe)
            }
            val title = Store.s(R.string.silence_title, i.title); val body = Store.s(R.string.silence_body, dur((now - i.at) / 1000)) + " " + why
            Store.add(Alert(JSONObject().put("kind", "stop").put("title", title).put("body", body).put("session", i.title).put("ts", now)))
            Notifier.show(ctx, Notifier.CH_ASK, title, body, body, i.key.hashCode(), Notifier.silentFor(Notifier.CH_ASK))
            p.edit().putString("told", (told() + i.key).joinToString(",")).apply()
        }
        schedule(ctx)
    }

    fun showDay(ctx: Context) {
        schedule(ctx)
        val d = days[dayKey()] ?: return; if (!daily || d.optInt("n") == 0) return
        val line = dayLine(d)
        Notifier.show(ctx, Notifier.CH_DAY, Store.s(R.string.day_title), line, (listOf(line) + dayTop(d).map { "• $it" }).joinToString("\n"), 903, Notifier.silentFor(Notifier.CH_DAY))
    }

    // ── 조용한 묶음 ──
    private fun bundle() = runCatching { JSONArray(p.getString("box", "[]")) }.getOrDefault(JSONArray())
    private fun lines(b: JSONArray) = (maxOf(0, b.length() - 8) until b.length()).map { b.getJSONObject(it) }.joinToString("\n") { "• " + SimpleDateFormat("HH:mm", Locale.getDefault()).format(Date(it.optLong("at"))) + "  " + it.optString("t") }
    private fun counts(b: JSONArray): String {
        val g = (0 until b.length()).groupingBy { b.getJSONObject(it).optString("g") }.eachCount()
        return listOf("done" to R.string.f_done, "ask" to R.string.f_ask, "usage" to R.string.f_usage, "reset" to R.string.f_reset).filter { (k, _) -> (g[k] ?: 0) > 0 }.joinToString(" · ") { (k, r) -> Store.s(r) + " " + g[k] }
    }
    /** 방해 금지 시간에 온 알림 하나를 묶음에 더함 (소리 없이 한 줄로만 보임) */
    fun bundle(ctx: Context, a: Alert) {
        val b = bundle(); b.put(JSONObject().put("t", a.title).put("g", a.group).put("at", System.currentTimeMillis())); while (b.length() > 50) b.remove(0)
        p.edit().putString("box", b.toString()).apply()
        Notifier.show(ctx, Notifier.CH_DONE, Store.s(R.string.bundle_now, b.length()), counts(b), lines(b), 904, silent = true)
        set(ctx, "bundle", 23, next(Store.quietTo))
    }
    /** 방해 금지 시간이 끝남: 그 사이 앱을 열어 보았으면 조용히 걷기만 */
    fun bundleEnd(ctx: Context) {
        val b = bundle(); if (b.length() == 0) return
        if (Store.quietNow()) { set(ctx, "bundle", 23, next(Store.quietTo)); return }   // 시간을 늘렸음
        p.edit().remove("box").apply()
        if (Store.lastSeen > b.getJSONObject(b.length() - 1).optLong("at")) { NotificationManagerCompat.from(ctx).cancel(904); return }
        Notifier.show(ctx, Notifier.CH_DONE, Store.s(R.string.bundle_end, b.length()), counts(b), lines(b), 904)
    }
}

class WorkReceiver : BroadcastReceiver() {
    override fun onReceive(ctx: Context, intent: Intent) {
        when (intent.getStringExtra("what")) { "silence" -> Work.checkSilence(ctx); "day" -> Work.showDay(ctx); "bundle" -> Work.bundleEnd(ctx) }
    }
}
