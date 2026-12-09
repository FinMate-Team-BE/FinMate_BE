package com.finmate.app.notifications

import org.junit.Test

private class RefreshStore(
    override var baseUrl: String?, override var accessToken: String?, override var refreshToken: String?,
    override var sessionExpired: Boolean = false,
) : SessionStore {
    override fun clearTokens() { accessToken = null; refreshToken = null }
}

/**
 * Unit report Function530: the original TokenRefresher.refresh runs against a store holding [storeAccess]/[storeRefresh]/[baseUrl] and an
 * HTTP fake answering [http]. With [switchDuringHttp] the store's refresh token becomes other-refresh while the HTTP call is in flight
 * (a logout and new login happened meanwhile).
 */
class TokenRefresherRefreshReportTest {
    @Test
    fun runSelectedCases() = ReportHarness.run("Function530") { input ->
        val store = RefreshStore(ReportHarness.nullableString(input, "baseUrl"), ReportHarness.nullableString(input, "storeAccess"),
            ReportHarness.nullableString(input, "storeRefresh"))
        var calls = 0
        val http = RefreshHttp { _, _ ->
            calls++
            if (input.getBoolean("switchDuringHttp")) store.refreshToken = "other-refresh"
            when (input.getString("http")) {
                "ok" -> RefreshHttpResult.Ok("new-access", "new-refresh")
                "rejected" -> RefreshHttpResult.Rejected
                else -> RefreshHttpResult.NetworkError
            }
        }
        val result = when (val r = TokenRefresher(store, http).refresh(ReportHarness.nullableString(input, "stale"))) {
            is RefreshResult.Ok -> "Ok:" + r.accessToken
            RefreshResult.Expired -> "Expired"
            RefreshResult.Network -> "Network"
        }
        mapOf("result" to result, "httpCalls" to calls, "storeAccess" to store.accessToken, "storeRefresh" to store.refreshToken,
              "sessionExpired" to store.sessionExpired)
    }
}
