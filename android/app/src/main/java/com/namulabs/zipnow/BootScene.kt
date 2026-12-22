// ZipNow 부팅 애니메이션 장면 (NowKit/Boot/gen_boot.py 가 만든 파일. 고치려면 거기서)
package com.namulabs.zipnow

internal object BootScene {
    const val LIGHT = 0xFFFF6390.toInt()
    const val DARK = 0xFFD0265A.toInt()
    const val MS = 980f
    val PARTS = arrayOf(
        "S|M41,33h26a8,8 0 0,1 8,8v26a8,8 0 0,1 -8,8h-26a8,8 0 0,1 -8,-8v-26a8,8 0 0,1 8,-8z|tr 80 440 0 1 io",
        "S|M54,33v7|a 480 540 0 1",
        "S|M54,46v4|a 600 660 0 1",
        "F|M52.0,55h4.0a3.5,3.5 0 0,1 3.5,3.5v7.0a3.5,3.5 0 0,1 -3.5,3.5h-4.0a3.5,3.5 0 0,1 -3.5,-3.5v-7.0a3.5,3.5 0 0,1 3.5,-3.5z|y 420 760 -20 0 io;a 380 460 0 1;p 54 55;sh 760 960 9",
        "W|760",
    )
}
