package com.namulabs.clanotinow

import org.json.JSONArray
import org.json.JSONObject
import org.junit.Assert.*
import org.junit.Test

class GuardTest {
    private val good = "https://github.com/kgy9948/PingMen/releases/download/v9.9.9/PingMen-9.9.9.apk"

    @Test fun updateOnlyFromOwnReleases() {
        assertTrue(Guard.ours(good))
        for (u in listOf(null, "", "http://github.com/kgy9948/PingMen/releases/download/v9/a.apk", "https://github.com/other/PingMen/releases/download/v9/a.apk", "https://github.com/kgy9948/Other/releases/download/v9/a.apk",
            "https://github.com.evil.example/kgy9948/PingMen/releases/download/v9/a.apk", "https://github.com/kgy9948/PingMen/releases/download/../../x/a.apk", "https://github.com/kgy9948/PingMen/releases/download/v9/a.apk?x", "https://github.com/kgy9948/PingMen/releases/download/v9")) assertFalse("$u", Guard.ours(u))
    }
    @Test fun digestAndAsset() {
        val h = "a".repeat(64)
        assertEquals(h, Guard.digest("sha256:" + "A".repeat(64))); assertNull(Guard.digest(null)); assertNull(Guard.digest("null")); assertNull(Guard.digest("sha256:xyz")); assertNull(Guard.digest("md5:$h"))
        val a = JSONArray("""[{"name":"ClaNotiNow-9.apk"},{"name":"PingMen.exe"},{"name":"PingMen-9.apk"}]""")
        assertEquals("PingMen-9.apk", Guard.apk(a)!!.getString("name")); assertNull(Guard.apk(null)); assertNull(Guard.apk(JSONArray("[1]")))
        val site = JSONObject("""{"repos":{"PingMen":[{"assets":[{"browser_download_url":"x","digest":"sha256:${"b".repeat(64)}"},{"browser_download_url":"$good","digest":"sha256:$h"}]}]}}""")
        assertEquals(h, Guard.siteDigest(site, good)); assertNull(Guard.siteDigest(site, "$good.x")); assertNull(Guard.siteDigest(JSONObject("{}"), good))
    }
    @Test fun deepJsonIsRefused() {
        assertTrue(Guard.shallow("""{"a":[1,{"b":"[[[[{{{{\\\"[["}]}""")); assertTrue(Guard.shallow("[" + "[],".repeat(5000) + "[]]"))
        assertFalse(Guard.shallow("[".repeat(60000)))
        assertThrows(IllegalArgumentException::class.java) { Guard.json("{\"a\":" .repeat(50000)) }
    }
    @Test fun sameMessageOnlyOnce() {
        val m = "cn1." + "q".repeat(40); val now = 1_800_000_000_000
        val l = Guard.seen("", m, now)!!; assertNull(Guard.seen(l, m, now + 5000)); assertNull(Guard.seen(l, m.take(30), now))
        val two = Guard.seen(l, "cn1." + "z".repeat(40), now)!!; assertNull(Guard.seen(two, m, now)); assertEquals(2, two.split(',').size)
        assertEquals(1, Guard.seen(l, "cn1." + "z".repeat(40), now + Guard.KEEP + 1)!!.split(',').size)   // 오래된 것은 잊음
        assertNotNull(Guard.seen("깨진,|,값|", m, now))
    }
    @Test fun pairing() {
        assertTrue(Guard.serverOk("https://ntfy.sh")); assertTrue(Guard.serverOk("https://my.host:8443/ntfy")); assertTrue(Guard.serverOk("http://10.0.2.2:80", true))
        for (s in listOf("http://ntfy.sh", "https://", "https://a b", "https://user@host", "https://h/?x", "https://h/#x", "javascript:1", "file:///x", "https://" + "a".repeat(300))) assertFalse(s, Guard.serverOk(s))
        assertTrue(Guard.topicOk("cnn_abcDEF123")); for (t in listOf("", "a/b", "../x", "a?b", "a".repeat(65), "한글")) assertFalse(t, Guard.topicOk(t))
    }
    @Test fun hiddenLetters() { assertEquals("ab\nc", Guard.clean("a\u202eb\nc\u2069\u0007")); assertEquals("그대로 👨‍👩‍👧", Guard.clean("그대로 👨‍👩‍👧")) }
}
