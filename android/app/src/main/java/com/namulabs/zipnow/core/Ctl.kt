package com.namulabs.zipnow.core

import java.util.concurrent.atomic.AtomicInteger
import java.util.concurrent.atomic.AtomicLong

/** 작업 조종간: 잠시 멈춤 · 이어 하기 · 취소와 진행 숫자. 작업 스레드가 쓰고 화면이 가끔 읽는다 */
class Ctl {
    @Volatile var cancelled = false; private set
    @Volatile var paused = false; private set
    private val lock = Object()
    val bytes = AtomicLong()
    val files = AtomicInteger()
    @Volatile var total = -1L
    @Volatile var filesTotal = -1
    @Volatile var cur = ""
    @Volatile var phase = ""
    /** 파이프처럼 멈춘 읽기를 깨우는 일 등 */
    @Volatile var onCancel: (() -> Unit)? = null

    fun cancel() { cancelled = true; synchronized(lock) { lock.notifyAll() }; runCatching { onCancel?.invoke() } }
    fun pause(v: Boolean) { paused = v; synchronized(lock) { lock.notifyAll() } }
    /** 멈춰 있으면 여기서 기다리고, 취소됐으면 던진다 */
    fun check() {
        if (paused && !cancelled) synchronized(lock) { while (paused && !cancelled) lock.wait(1000) }
        if (cancelled) throw Cancelled()
    }
    fun add(n: Long) { bytes.addAndGet(n); check() }
}
