using ProMoq.Web.Ai;

namespace ProMoq.Web.Mocks;

/// <summary>
/// Puts a question's options in a random order and remaps the correct index (S3.2.3, review finding C2), so the
/// correct answer's position doesn't follow the generator's habits. Pure: drawing a permutation and applying it are
/// separate, so the builder can draw every permutation up front from one <see cref="Random"/> before its parallel loop.
/// </summary>
public static class OptionShuffle
{
    /// <summary>
    /// A uniformly random permutation of the option positions. Entry <c>i</c> is the original index of the option that
    /// moves to position <c>i</c>. <see cref="Random"/> isn't thread-safe, so call this from one caller at a time.
    /// </summary>
    public static int[] Draw(Random random)
    {
        ArgumentNullException.ThrowIfNull(random);
        int[] order = [.. Enumerable.Range(0, GeneratedQuestion.OptionCount)];
        random.Shuffle(order);
        return order;
    }

    /// <summary>
    /// The question with its options in <paramref name="order"/> and <see cref="GeneratedQuestion.CorrectOptionIndex"/>
    /// remapped, so the correct option's text is unchanged. Everything else is kept as it is.
    /// </summary>
    /// <param name="question">A question that passed the code checks: four options and a valid index.</param>
    /// <param name="order">A permutation from <see cref="Draw"/>.</param>
    public static GeneratedQuestion Apply(GeneratedQuestion question, IReadOnlyList<int> order)
    {
        ArgumentNullException.ThrowIfNull(question);
        ArgumentNullException.ThrowIfNull(order);
        var count = GeneratedQuestion.OptionCount;
        if (question.Options is null || question.Options.Count != count
            || question.CorrectOptionIndex < 0 || question.CorrectOptionIndex >= count)
        {
            throw new ArgumentException($"Only a question with {count} options and a valid correct index can be shuffled.", nameof(question));
        }

        if (order.Count != count || order.Distinct().Count() != count || order.Any(i => i < 0 || i >= count))
        {
            throw new ArgumentException($"The order must be a permutation of 0 to {count - 1}.", nameof(order));
        }

        var options = new string[count];
        var correct = -1;
        for (var position = 0; position < count; position++)
        {
            options[position] = question.Options[order[position]];
            if (order[position] == question.CorrectOptionIndex)
            {
                correct = position;
            }
        }

        return question with { Options = options, CorrectOptionIndex = correct };
    }
}
