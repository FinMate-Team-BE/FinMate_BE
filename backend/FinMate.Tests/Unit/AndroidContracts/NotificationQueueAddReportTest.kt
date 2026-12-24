package com.finmate.app.notifications

import java.io.File
import java.nio.file.Files
import org.junit.Test

/**
 * Unit report Function528: the queue file starts with [existing] items q1..qN (written without a limit), or holds broken JSON, or is absent;
 * the original NotificationQueue.add then appends [newId] under [maxItems]. The result is read back from the file by a fresh queue.
 */
class NotificationQueueAddReportTest {
    @Test
    fun runSelectedCases() = ReportHarness.run("Function528") { input ->
        val file = File(Files.createTempDirectory("report-queue").toFile(), "queue.json")
        when (input.getString("fileState")) {
            "corrupt" -> file.writeText("[{\"id\":\"q1\",\"packageName\"")
            "items" -> {
                val seed = NotificationQueue(file, maxItems = 1000)
                for (i in 1..input.getInt("existing")) seed.add(QueuedNotification("q$i", "pkg", "t$i", "b$i", i.toLong()))
            }
        }
        val item = QueuedNotification(input.getString("newId"), "com.vcb", "VCB", "-50,000 VND", 99L)
        NotificationQueue(file, maxItems = input.getInt("maxItems")).add(item)
        val stored = NotificationQueue(file).all()
        mapOf("ids" to stored.joinToString("|") { it.id }, "size" to stored.size,
              "newItemIntact" to (stored.lastOrNull() == item))
    }
}
