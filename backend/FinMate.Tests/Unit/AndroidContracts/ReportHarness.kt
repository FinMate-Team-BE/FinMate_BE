package com.finmate.app.notifications

import java.io.File
import java.security.MessageDigest
import java.time.Instant
import org.json.JSONArray
import org.json.JSONObject
import org.junit.Assert.assertEquals

/**
 * Shared runner for the unit-report Kotlin harnesses: reads the executed fixture catalog and the selected case ids, runs [check] for each
 * selected case of [functionId] and appends one JSON result line per case to REPORT_OUTPUT. [check] returns the observed values, which are
 * compared field by field with the case's expected values. Any mismatch fails the JUnit test too.
 */
object ReportHarness {
    fun nullableString(o: JSONObject, key: String): String? = if (o.isNull(key)) null else o.getString(key)

    private fun text(value: Any?): String = if (value == null || value == JSONObject.NULL) "null" else value.toString()

    fun run(functionId: String, check: (JSONObject) -> Map<String, Any?>) {
        val bytes = File(System.getenv("REPORT_CATALOG")!!).readBytes()
        val hash = MessageDigest.getInstance("SHA-256").digest(bytes).joinToString("") { "%02x".format(it) }
        val cases = JSONObject(String(bytes, Charsets.UTF_8)).getJSONArray("cases")
        val chosen = JSONArray(File(System.getenv("REPORT_SELECTED")!!).readText(Charsets.UTF_8))
        val selected = (0 until chosen.length()).map { chosen.getString(it) }.toSet()
        val output = File(System.getenv("REPORT_OUTPUT")!!)
        var failures = 0
        for (i in 0 until cases.length()) {
            val data = cases.getJSONObject(i)
            if (data.getString("functionId") != functionId || data.getString("id") !in selected) continue
            val trace = "REPORT_CASE {\"caseId\":" + JSONObject.quote(data.getString("id")) + ",\"fixtureSha256\":\"" + hash + "\"}"
            var outcome = "Passed"
            var error = ""
            try {
                val expected = data.getJSONObject("expected")
                val actual = check(data.getJSONObject("input"))
                for ((key, value) in actual) {
                    if (text(value) != text(expected.opt(key))) throw AssertionError("$key: expected ${text(expected.opt(key))}, actual ${text(value)}")
                }
            } catch (e: Throwable) {
                outcome = "Failed"; error = e.stackTraceToString(); failures++
            }
            val line = JSONObject().put("Name", data.getString("testName")).put("Outcome", outcome)
                .put("EndTime", Instant.now().toString()).put("Output", trace).put("Error", error)
            synchronized(this) { output.appendText(line.toString() + "\n", Charsets.UTF_8) }
        }
        assertEquals("failed report cases for $functionId", 0, failures)
    }
}
