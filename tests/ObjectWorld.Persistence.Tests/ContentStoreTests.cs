using System.Text;
using ObjectWorld.Core.Files;

namespace ObjectWorld.Persistence.Tests;

/// <summary>Contents by hash (Spec 41 §1), on disk and in memory.</summary>
public sealed class ContentStoreTests : IDisposable
{
    private readonly string _folder = TestSupport.TempDirectory();

    public void Dispose() => Directory.Delete(_folder, recursive: true);

    private DiskContentStore Disk() => new(Path.Combine(_folder, "store"));

    private IContentStore Create(bool disk) => disk ? Disk() : new InMemoryContentStore();

    private string[] AllFiles() => Directory.GetFiles(_folder, "*", SearchOption.AllDirectories);

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Bytes_in_are_bytes_out_and_the_same_contents_are_stored_once(bool disk)
    {
        var store = Create(disk);
        var bytes = Enumerable.Range(0, 300_000).Select(i => (byte)(i * 7)).ToArray();

        var first = store.Add(bytes);
        var second = store.Add(bytes);
        var empty = store.Add([]);

        Assert.Equal(first, second);
        Assert.True(ContentRef.IsHash(first.Hash));
        Assert.Equal(bytes.Length, first.Size);
        Assert.Equal(bytes, store.ReadAll(first));
        Assert.Empty(store.ReadAll(empty));
        Assert.Equal(2, store.List().Count);
        Assert.Null(store.Verify(first));

        using var stream = store.Open(first);
        Assert.True(stream.CanSeek);
        Assert.False(stream.CanWrite);
        stream.Position = 1000;
        Assert.Equal(bytes[1000], stream.ReadByte());
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void A_content_over_the_limit_is_refused_and_leaves_nothing(bool disk)
    {
        var store = Create(disk);

        Assert.Throws<ContentStoreException>(() => store.Add(new MemoryStream(new byte[101]), maxBytes: 100));
        Assert.Empty(store.List());
        Assert.Equal(100, store.Add(new MemoryStream(new byte[100]), maxBytes: 100).Size);
        Assert.DoesNotContain(AllFiles(), f => f.EndsWith(".tmp", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void A_deleted_or_unknown_content_is_missing(bool disk)
    {
        var store = Create(disk);
        var content = store.Add("a"u8.ToArray());

        Assert.True(store.Delete(content.Hash));
        Assert.False(store.Delete(content.Hash));
        Assert.False(store.Exists(content.Hash));
        Assert.Throws<ContentStoreException>(() => store.Open(content));
        Assert.NotNull(store.Verify(content));
    }

    [Theory]
    [InlineData("write")]
    [InlineData("flush")]
    [InlineData("move")]
    public void A_write_that_stops_at_any_step_leaves_no_content(string step)
    {
        var store = Disk();
        var kept = store.Add("kept"u8.ToArray());
        store.BeforeStep = s =>
        {
            if (s == step)
                throw new IOException("There is not enough space on the disk.");
        };

        var error = Assert.Throws<ContentStoreException>(() => store.Add("new"u8.ToArray()));

        Assert.Contains("not enough space", error.Message);
        Assert.Equal(kept.Hash, Assert.Single(store.List()).Hash);
        Assert.Single(AllFiles());
    }

    [Fact]
    public void Cancelling_a_write_leaves_nothing()
    {
        Assert.ThrowsAny<OperationCanceledException>(() => Disk().Add(new MemoryStream(new byte[10]), cancellationToken: new CancellationToken(canceled: true)));
        Assert.Empty(AllFiles());
    }

    [Fact]
    public void Damage_is_reported_and_adding_the_contents_again_repairs_it()
    {
        var store = Disk();
        var bytes = Encoding.UTF8.GetBytes("some contents");
        var content = store.Add(bytes);

        File.WriteAllText(store.PathOf(content.Hash), "SOME CONTENTS");
        Assert.Throws<ContentStoreException>(() => store.ReadAll(content));
        Assert.Contains("damaged", store.Verify(content));

        File.WriteAllText(store.PathOf(content.Hash), "short");
        Assert.Throws<ContentStoreException>(() => store.Open(content));

        Assert.Equal(content, store.Add(bytes));
        Assert.Equal(bytes, store.ReadAll(content));
    }

    [Theory]
    [InlineData("")]
    [InlineData("..")]
    [InlineData("../../../../../../../../../../../../../../../../../../../../../secret")]
    [InlineData("ABCDEFABCDEFABCDEFABCDEFABCDEFABCDEFABCDEFABCDEFABCDEFABCDEFABCD")]
    public void Only_a_checked_hash_becomes_a_path(string hash)
    {
        var store = Disk();
        Assert.False(store.Exists(hash));
        Assert.False(store.Delete(hash));
        Assert.Throws<ContentStoreException>(() => store.Open(new ContentRef(hash, 1)));
    }

    [Fact]
    public void Leftovers_of_an_interrupted_write_are_not_listed_and_can_be_removed()
    {
        var store = Disk();
        store.Add("a"u8.ToArray());
        var leftover = Path.Combine(store.Folder, "left.tmp");
        File.WriteAllText(leftover, "half");

        Assert.Single(store.List());
        store.DeleteLeftovers(DateTimeOffset.UtcNow.AddDays(-1));
        Assert.True(File.Exists(leftover));
        store.DeleteLeftovers(DateTimeOffset.UtcNow.AddDays(1));
        Assert.False(File.Exists(leftover));
        Assert.Single(store.List());
    }

    [Fact]
    public void A_large_content_is_streamed_in_not_held_in_memory()
    {
        var store = Disk();
        const long size = 100L * 1024 * 1024;
        var before = GC.GetAllocatedBytesForCurrentThread();

        var content = store.Add(new PatternStream(size));

        Assert.True(GC.GetAllocatedBytesForCurrentThread() - before < 5 * 1024 * 1024);
        Assert.Equal(size, content.Size);
        Assert.Throws<ContentStoreException>(() => store.ReadAll(content));
    }

    /// <summary>A long stream made up as it is read.</summary>
    private sealed class PatternStream(long length) : Stream
    {
        private long _position;
        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => length;
        public override long Position { get => _position; set => throw new NotSupportedException(); }
        public override int Read(byte[] buffer, int offset, int count)
        {
            var read = (int)Math.Min(count, length - _position);
            Array.Fill(buffer, (byte)(_position / 81920), offset, read);
            _position += read;
            return read;
        }
        public override void Flush() { }
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }
}
