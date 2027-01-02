// 여러 코어로 압축하는 줄: 들어온 것을 조각으로 잘라 저마다 다른 코어에서 압축하고, 나온 것은 차례대로 씀
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Threading.Tasks;

namespace ZipNow
{
    /// <summary>쓰기 전용. 다 쓰면 Finish 를 불러야 끝까지 나감 (부르지 않고 닫으면 하던 것을 버림)</summary>
    sealed class Line : Stream
    {
        readonly Stream _to; readonly int _size, _keep, _width; readonly SemaphoreSlim _slots; readonly CancellationToken _ct; Func<byte[], int, int, bool, byte[]> _f; readonly Action<int> _done; readonly Queue<Task<byte[]>> _q = new Queue<Task<byte[]>>(); readonly ConcurrentBag<byte[]> _free = new ConcurrentBag<byte[]>(); byte[] _b; int _dict, _n; public long Wrote;
        /// <summary>들어온 차례대로 한 번씩 (CRC 를 셀 때) · 다 쓴 뒤 덧붙일 것</summary>
        public Action<byte[], int, int> Seen; public Func<byte[]> Tail;
        /// <param name="f">(버퍼, 앞 조각의 꼬리 길이, 이번 길이, 마지막인지) → 압축한 것</param>
        public Line(Stream to, int size, int keep, int width, SemaphoreSlim slots, CancellationToken ct, Func<byte[], int, int, bool, byte[]> f, Action<int> done = null) { _to = to; _size = size; _keep = keep; _width = Math.Max(1, width); _slots = slots ?? new SemaphoreSlim(_width); _ct = ct; _f = f; _done = done; }
        public override void Write(byte[] b, int o, int c)
        {
            Seen?.Invoke(b, o, c); while (c > 0) { if (_n == _size) Send(false); if (_b == null) _b = New(Math.Min(_keep + _size, _keep + Math.Max(c, 1 << 16))); if (_b.Length < _dict + _size && _b.Length - _dict - _n == 0) { var x = New(Math.Min(_keep + _size, _b.Length * 2)); Buffer.BlockCopy(_b, 0, x, 0, _dict + _n); _b = x; } int k = Math.Min(c, Math.Min(_size - _n, _b.Length - _dict - _n)); Buffer.BlockCopy(b, o, _b, _dict + _n, k); _n += k; o += k; c -= k; }
        }
        byte[] New(int n) { if (n >= _keep + _size && _free.TryTake(out var b)) return b; return new byte[n]; }
        void Send(bool last)
        {
            _ct.ThrowIfCancellationRequested(); var b = _b ?? new byte[0]; int dict = _dict, n = _n; if (!last) { int have = dict + n, k = Math.Min(_keep, have); var next = New(_keep + _size); Buffer.BlockCopy(b, have - k, next, 0, k); _b = next; _dict = k; _n = 0; }
            var f = _f; Func<byte[]> go = () => { _slots.Wait(_ct); try { var r = f(b, dict, n, last); _done?.Invoke(n); if (b.Length == _keep + _size) _free.Add(b); return r; } finally { _slots.Release(); } };
            if (last && _q.Count == 0) { Put(go()); return; } _q.Enqueue(Task.Factory.StartNew(go, CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default)); while (_q.Count > (last ? 0 : _width)) Put(Of(_q.Dequeue()));
        }
        /// <summary>여기서 조각을 끊고, 다음부터는 다른 방법으로</summary>
        public void Turn(Func<byte[], int, int, bool, byte[]> f) { if (_n > 0) Send(false); _f = f; }
        void Put(byte[] r) { _to.Write(r, 0, r.Length); Wrote += r.Length; }
        static byte[] Of(Task<byte[]> t) { try { return t.Result; } catch (AggregateException ex) { System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(ex.GetBaseException()).Throw(); throw; } }
        public void Finish() { Send(true); if (Tail != null) Put(Tail()); _b = null; _n = _dict = 0; }
        protected override void Dispose(bool d) { if (d) { foreach (var t in _q) try { t.Wait(); } catch (AggregateException) { } _q.Clear(); } base.Dispose(d); }
        public override bool CanRead => false; public override bool CanSeek => false; public override bool CanWrite => true; public override long Length => throw new NotSupportedException(); public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
        public override void Flush() { } public override int Read(byte[] b, int o, int c) => throw new NotSupportedException(); public override long Seek(long o, SeekOrigin s) => throw new NotSupportedException(); public override void SetLength(long v) => throw new NotSupportedException();
    }
}
