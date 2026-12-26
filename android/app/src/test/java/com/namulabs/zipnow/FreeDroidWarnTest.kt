// FreeDroidWarn.kt 의 규칙 시험 (원본: NowKit/Android/FreeDroidWarnTest.kt). src/test 에 복사하고 package 만 바꿈
package com.namulabs.zipnow

import android.content.Intent
import org.junit.Assert.assertFalse
import org.junit.Assert.assertTrue
import org.junit.Test

class FreeDroidWarnTest {
    private val icon = setOf(Intent.CATEGORY_LAUNCHER)

    @Test fun unanswered_is_due_at_every_start() { assertTrue(FreeDroidWarn.due(false, 0, 1)); assertTrue(FreeDroidWarn.due(false, 0, 90000)) }
    @Test fun until_update_is_quiet_for_this_version_only() {
        assertFalse(FreeDroidWarn.due(false, 24, 24)); assertTrue(FreeDroidWarn.due(false, 24, 25))
        assertFalse("an older version is no update", FreeDroidWarn.due(false, 24, 23))
    }
    @Test fun never_stays_never() { assertFalse(FreeDroidWarn.due(true, 0, 1)); assertFalse(FreeDroidWarn.due(true, 24, 25)) }

    @Test fun only_the_app_icon_is_a_normal_start() {
        assertTrue(FreeDroidWarn.normal(Intent.ACTION_MAIN, icon, false, false))
        assertTrue(FreeDroidWarn.normal(Intent.ACTION_MAIN, setOf(Intent.CATEGORY_LEANBACK_LAUNCHER), false, false))
        assertFalse("marked by the app", FreeDroidWarn.normal(Intent.ACTION_MAIN, icon, false, true))
        assertFalse("link or file", FreeDroidWarn.normal(Intent.ACTION_MAIN, icon, true, false))
        assertFalse("shortcut, tile, widget", FreeDroidWarn.normal(Intent.ACTION_VIEW, null, false, false))
        assertFalse("share menu", FreeDroidWarn.normal(Intent.ACTION_SEND, setOf(Intent.CATEGORY_DEFAULT), false, false))
        assertFalse("explicit intent", FreeDroidWarn.normal(null, null, false, false))
    }
}
