package com.finmate.app.notifications

import java.io.File
import java.nio.file.Files
import org.junit.Test

private class DrainStore(
    override var baseUrl: String?, override var accessToken: String?,
    override var refreshToken: String? = "old-refresh", override var sessionExpired: Boolean = false,
) : SessionStore {
    override fun clearTokens() { accessToken = null; refreshToken = null }
}

/**
 * Unit report Function529: a queue of [queued] items (a, b, c, ...; the first starting at [startAttempts]) is drained by the original
 * NotificationSender. Each post answers the next token of [script] (S success, R retryable, X rejected, U unauthorized, N network; S after
 * the script ends); a 401 asks the real TokenRefresher, whose HTTP answers [refresh].
 */
class NotificationSenderDrainReportTest {
    @Test
    fun runSelectedCases() = ReportHarness.run("Function529") { input ->
        val queue = NotificationQueue(File(Files.createTempDirectory("report-drain").toFile(), "queue.json"))
        for (i in 0 until input.getInt("queued")) {
            val id = ('a' + i).toString()
            queue.add(QueuedNotification(id, "pkg", "t", "b", i.toLong(), if (i == 0) input.getInt("startAttempts") else 0))
        }
        val store = DrainStore(ReportHarness.nullableString(input, "baseUrl"), ReportHarness.nullableString(input, "accessToken"))
        val script = input.getString("script").split(",").filter { it.isNotEmpty() }
        val posts = mutableListOf<String>()
        val http = AnalyzeHttp { _, token, item ->
            val step = script.getOrElse(posts.size) { "S" }
            posts += "${item.id}@$token"
            when (step) {
                "R" -> AnalyzeOutcome.Retryable
                "X" -> AnalyzeOutcome.Rejected
                "U" -> AnalyzeOutcome.Unauthorized
                "N" -> AnalyzeOutcome.NetworkError
                else -> AnalyzeOutcome.Success
            }
        }
        var refreshCalls = 0
        val refreshHttp = RefreshHttp { _, _ ->
            refreshCalls++
            when (input.getString("refresh")) {
                "ok" -> RefreshHttpResult.Ok("new-access", "new-refresh")
                "rejected" -> RefreshHttpResult.Rejected
                else -> RefreshHttpResult.NetworkError
            }
        }
        NotificationSender(queue, store, TokenRefresher(store, refreshHttp), http, input.getInt("maxAttempts")).drain()
        mapOf("posted" to posts.joinToString("|"), "left" to queue.all().joinToString("|") { "${it.id}:${it.attempts}" },
              "refreshCalls" to refreshCalls, "sessionExpired" to store.sessionExpired)
    }
}
