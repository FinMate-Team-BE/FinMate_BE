package com.finmate.app.notifications

import org.junit.Test

/** Unit report Function527: each selected fixture calls the original internal shouldReport from ListenerStatus.kt. */
class ListenerShouldReportReportTest {
    @Test
    fun runSelectedCases() = ReportHarness.run("Function527") { input ->
        mapOf("report" to shouldReport(
            ReportHarness.nullableString(input, "lastKey"), input.getLong("lastAtMs"), input.getString("key"),
            input.getLong("nowMs"), input.getBoolean("force")))
    }
}
