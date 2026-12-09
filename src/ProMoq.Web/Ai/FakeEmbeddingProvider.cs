using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text;
using Microsoft.Extensions.Options;

namespace ProMoq.Web.Ai;

/// <summary>
/// Deterministic unit vectors seeded from a SHA-256 of the text, so the same text always gives the same vector,
/// across processes and machines. The input type is ignored, so a query matches a document with identical text.
/// Similar texts don't give similar vectors: this exercises plumbing, not retrieval quality.
/// </summary>
public sealed class FakeEmbeddingProvider : IEmbeddingProvider
{
    private readonly int _dimensions;

    public FakeEmbeddingProvider(IOptions<EmbeddingOptions> options)
    {
        ArgumentNullException.ThrowIfNull(options);
        _dimensions = options.Value.Dimensions;
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(_dimensions, "Embedding:Dimensions");
    }

    public Task<IReadOnlyList<float[]>> EmbedAsync(
        IReadOnlyList<string> texts, EmbeddingInputType inputType, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(texts);
        cancellationToken.ThrowIfCancellationRequested();

        IReadOnlyList<float[]> vectors = texts.Select(Embed).ToArray();
        return Task.FromResult(vectors);
    }

    private float[] Embed(string text)
    {
        ArgumentNullException.ThrowIfNull(text);

        Span<byte> hash = stackalloc byte[SHA256.HashSizeInBytes];
        SHA256.HashData(Encoding.UTF8.GetBytes(text), hash);
        var state = BinaryPrimitives.ReadUInt64LittleEndian(hash);

        var vector = new float[_dimensions];
        double sumOfSquares = 0;
        for (var i = 0; i < vector.Length; i++)
        {
            // SplitMix64: a fixed, documented generator, unlike System.Random whose sequence isn't guaranteed.
            state += 0x9E3779B97F4A7C15UL;
            var z = state;
            z = (z ^ (z >> 30)) * 0xBF58476D1CE4E5B9UL;
            z = (z ^ (z >> 27)) * 0x94D049BB133111EBUL;
            z ^= z >> 31;

            var value = ((z >> 11) * (1.0 / (1UL << 53)) * 2.0) - 1.0; // [-1, 1)
            vector[i] = (float)value;
            sumOfSquares += value * value;
        }

        var norm = (float)Math.Sqrt(sumOfSquares);
        if (norm > 0)
        {
            for (var i = 0; i < vector.Length; i++)
            {
                vector[i] /= norm;
            }
        }

        return vector;
    }
}
