using Lorekeeper.Core.Rag;

namespace Lorekeeper.Tests.Core;

public class TextAnalyzerTests
{
    [Test]
    public void Tokenize_lowercases_drops_stopwords_and_folds_plurals()
    {
        var tokens = TextAnalyzer.Tokenize("The Lanterns of the Mere");

        Assert.That(tokens, Is.EqualTo(new[] { "lantern", "mere" }));
    }
}

public class TopKTests
{
    [Test]
    public void Keeps_the_k_best_in_descending_order()
    {
        var top = new TopK<string>(2, string.CompareOrdinal);
        top.Offer(1, "a");
        top.Offer(3, "b");
        top.Offer(2, "c");
        top.Offer(0.5, "d");

        Assert.That(top.ToSortedList().Select(p => p.Value), Is.EqualTo(new[] { "b", "c" }));
    }
}

public class Bm25RetrieverTests
{
    private static readonly Chunk[] Corpus =
    [
        Chunks.Of("bell", "The great bell named Patience rang across the water."),
        Chunks.Of("ferry", "The ferry crosses the Mere when the fog lifts."),
        Chunks.Of("oil", "Reedseed oil burns clean in the causeway lamps."),
    ];

    [Test]
    public void Ranks_the_chunk_that_contains_the_rare_term_first()
    {
        var hits = new Bm25Retriever(Corpus).Search("who rang the bell", 3);

        Assert.That(hits[0].Chunk.Id, Is.EqualTo("bell"));
    }

    [Test]
    public void Returns_nothing_for_unknown_terms()
    {
        Assert.That(new Bm25Retriever(Corpus).Search("dragon", 3), Is.Empty);
    }
}

public class HashingEmbedderTests
{
    [Test]
    public void Fnv1a_matches_the_reference_vectors()
    {
        Assert.Multiple(() =>
        {
            Assert.That(HashingEmbedder.Fnv1A(string.Empty), Is.EqualTo(2166136261u));
            Assert.That(HashingEmbedder.Fnv1A("a"), Is.EqualTo(0xE40C292Cu));
        });
    }

    [Test]
    public void Vectors_are_unit_length_and_deterministic()
    {
        var embedder = new HashingEmbedder();
        var a = embedder.Embed("salt bread for hungry travellers");
        var b = embedder.Embed("salt bread for hungry travellers");

        Assert.Multiple(() =>
        {
            Assert.That(Math.Sqrt(a.Sum(x => x * x)), Is.EqualTo(1.0).Within(1e-5));
            Assert.That(a, Is.EqualTo(b));
        });
    }

    [Test]
    public void Shared_words_score_higher_than_unrelated_text()
    {
        var embedder = new HashingEmbedder();
        var query = embedder.Embed("bread for travellers");
        var related = embedder.Embed("the house keeps salt bread for travellers");
        var unrelated = embedder.Embed("the ferry crosses in fog");

        Assert.That(Dot(query, related), Is.GreaterThan(Dot(query, unrelated)));
    }

    private static double Dot(float[] x, float[] y) => x.Zip(y, (a, b) => (double)a * b).Sum();
}

public class HybridRetrieverTests
{
    [Test]
    public void Reciprocal_rank_fusion_prefers_agreement_over_a_single_first_place()
    {
        Chunk x = Chunks.Of("x", "x"), y = Chunks.Of("y", "y"), z = Chunks.Of("z", "z");
        var hybrid = new HybridRetriever([new FixedRetriever("a", x, y), new FixedRetriever("b", y, z)]);

        var ranked = hybrid.Search("anything", 3).Select(h => h.Chunk.Id).ToList();

        // y: 1/62 + 1/61 beats x: 1/61 and z: 1/62.
        Assert.That(ranked, Is.EqualTo(new[] { "y", "x", "z" }));
    }
}

public class ChunkerTests
{
    private const string Markdown = """
        # The Lantern House

        ## Guest-bread

        By old custom the Lantern House keeps salt bread for every traveller who knocks.

        Nobody who comes to the door hungry is ever asked to pay for the bread.

        ## Lamps

        The causeway lamps burn reedseed oil.
        """;

    private static readonly LoreDocument Document = new("lantern-house", Markdown);

    [Test]
    public void Heading_chunks_carry_their_heading_path_and_stable_ids()
    {
        var chunks = new HeadingChunker(HeuristicTokenEstimator.Instance, 200).Split(Document);

        Assert.Multiple(() =>
        {
            Assert.That(chunks, Has.Count.EqualTo(2));
            Assert.That(chunks[0].Heading, Is.EqualTo("The Lantern House > Guest-bread"));
            Assert.That(chunks[0].Text, Does.StartWith("The Lantern House > Guest-bread\n"));
            Assert.That(chunks[0].Id, Does.StartWith("lantern-house#guest-bread"));
            Assert.That(chunks[1].Text, Does.Contain("reedseed oil"));
        });
    }

    [Test]
    public void Heading_chunker_packs_whole_paragraphs_under_the_limit()
    {
        var chunks = new HeadingChunker(HeuristicTokenEstimator.Instance, 30).Split(Document);
        var guestBread = chunks.Where(c => c.Heading.EndsWith("Guest-bread", StringComparison.Ordinal)).ToList();

        Assert.Multiple(() =>
        {
            Assert.That(guestBread, Has.Count.EqualTo(2), "two paragraphs that do not fit together");
            Assert.That(guestBread.Select(c => c.Id).Distinct().Count(), Is.EqualTo(2));
        });
    }

    [Test]
    public void Window_chunks_overlap()
    {
        var text = string.Join(' ', Enumerable.Range(1, 200).Select(i => "word" + i));
        var chunks = new FixedWindowChunker(HeuristicTokenEstimator.Instance, 40, 10).Split(new LoreDocument("doc", text));

        Assert.That(chunks, Has.Count.GreaterThan(2));
        for (var i = 1; i < chunks.Count; i++)
        {
            var previousLastWord = chunks[i - 1].Text.Split(' ')[^1];
            Assert.That(chunks[i].Text.Split(' '), Does.Contain(previousLastWord), $"chunk {i} should repeat the end of chunk {i - 1}");
        }
    }
}
