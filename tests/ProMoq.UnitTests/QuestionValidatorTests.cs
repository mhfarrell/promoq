using FluentAssertions;
using ProMoq.Web.Ai;
using ProMoq.Web.Mocks;

namespace ProMoq.UnitTests;

public class QuestionValidatorTests
{
    private static readonly HashSet<long> Retrieved = [11, 22, 33];

    private static GeneratedQuestion Valid(
        string stem = "Which bone is the longest?",
        IReadOnlyList<string>? options = null,
        int correct = 2,
        string explanation = "The femur is the longest bone.",
        IReadOnlyList<long>? cited = null) =>
        new(stem, options ?? ["Femur", "Tibia", "Humerus", "Radius"], correct, explanation, cited ?? [11, 22]);

    [Fact]
    public void S3_2_3_AC1_A_valid_question_passes_trimmed()
    {
        var result = QuestionValidator.Validate(
            Valid(stem: "  Stem?  ", options: [" A ", "B", "C", "D"], explanation: " Why. "), Retrieved);

        result.IsValid.Should().BeTrue();
        result.Defect.Should().Be(QuestionDefect.None);
        result.Question!.Stem.Should().Be("Stem?");
        result.Question.Options.Should().Equal("A", "B", "C", "D");
        result.Question.Explanation.Should().Be("Why.");
        result.Question.CorrectOptionIndex.Should().Be(2);
        result.Question.CitedPassageIds.Should().Equal(11, 22);
    }

    [Theory]
    [InlineData(3)]
    [InlineData(5)]
    public void S3_2_3_AC1_Not_four_options_fails(int count)
    {
        var options = Enumerable.Range(1, count).Select(i => $"Option {i}").ToArray();

        QuestionValidator.Validate(Valid(options: options), Retrieved).Defect
            .Should().Be(QuestionDefect.WrongOptionCount);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData(null)]
    public void S3_2_3_AC1_An_empty_option_fails(string? empty)
    {
        QuestionValidator.Validate(Valid(options: ["A", "B", empty!, "D"]), Retrieved).Defect
            .Should().Be(QuestionDefect.EmptyOption);
    }

    [Theory]
    [InlineData("Femur", "Femur")]
    [InlineData("Femur", " femur ")]
    public void S3_2_3_AC1_Duplicate_options_fail(string first, string second)
    {
        QuestionValidator.Validate(Valid(options: [first, "Tibia", second, "Radius"]), Retrieved).Defect
            .Should().Be(QuestionDefect.DuplicateOptions);
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(4)]
    public void S3_2_3_AC1_A_correct_index_out_of_range_fails(int correct)
    {
        QuestionValidator.Validate(Valid(correct: correct), Retrieved).Defect
            .Should().Be(QuestionDefect.CorrectIndexOutOfRange);
    }

    [Theory]
    [InlineData(" ", "Why.", QuestionDefect.EmptyStem)]
    [InlineData("Stem?", "", QuestionDefect.EmptyExplanation)]
    public void S3_2_1_AC1_An_empty_stem_or_explanation_fails(string stem, string explanation, QuestionDefect defect)
    {
        QuestionValidator.Validate(Valid(stem: stem, explanation: explanation), Retrieved).Defect.Should().Be(defect);
    }

    [Fact]
    public void S3_2_1_AC1_Missing_output_fails()
    {
        QuestionValidator.Validate(null, Retrieved).Defect.Should().Be(QuestionDefect.Missing);
    }

    [Fact]
    public void S3_2_1_AC1_No_cited_passage_fails()
    {
        QuestionValidator.Validate(Valid(cited: []), Retrieved).Defect.Should().Be(QuestionDefect.NoCitations);
    }

    [Fact]
    public void S3_2_1_AC3_An_invented_citation_fails()
    {
        QuestionValidator.Validate(Valid(cited: [11, 99]), Retrieved).Defect
            .Should().Be(QuestionDefect.UnknownCitation);
    }

    [Fact]
    public void S3_2_1_AC2_Cited_ids_are_deduplicated_in_order()
    {
        QuestionValidator.Validate(Valid(cited: [22, 11, 22, 11]), Retrieved).Question!.CitedPassageIds
            .Should().Equal(22, 11);
    }

    [Theory]
    [InlineData("stem")]
    [InlineData("option")]
    [InlineData("explanation")]
    public void S3_2_3_AC1_Text_at_the_limit_passes(string field)
    {
        QuestionValidator.Validate(WithLength(field, extra: 0), Retrieved).IsValid.Should().BeTrue();
    }

    [Theory]
    [InlineData("stem")]
    [InlineData("option")]
    [InlineData("explanation")]
    public void S3_2_3_AC1_Runaway_text_fails(string field)
    {
        QuestionValidator.Validate(WithLength(field, extra: 1), Retrieved).Defect.Should().Be(QuestionDefect.TooLong);
    }

    private static GeneratedQuestion WithLength(string field, int extra) => field switch
    {
        "stem" => Valid(stem: new string('s', QuestionValidator.MaxStemLength + extra)),
        "option" => Valid(options: ["Femur", "Tibia", new string('o', QuestionValidator.MaxOptionLength + extra), "Radius"]),
        "explanation" => Valid(explanation: new string('e', QuestionValidator.MaxExplanationLength + extra)),
        _ => throw new ArgumentOutOfRangeException(nameof(field)),
    };


    [Theory]
    [InlineData("Both of these")]
    [InlineData("Both A and B")]
    [InlineData("A and C only")]
    [InlineData("Neither A nor B")]
    [InlineData("Either A or B")]
    [InlineData("All except B")]
    [InlineData("A, B, and C")]
    [InlineData("A and C")]
    [InlineData("All of the above")]
    [InlineData("none of these")]
    [InlineData("Both of the options")]
    [InlineData("Neither of the above")]
    public void S3_2_3_AC5_Positional_option_fails(string option) =>
        QuestionValidator.Validate(Valid(options: ["Femur", "Tibia", "Humerus", option]), Retrieved).Defect
            .Should().Be(QuestionDefect.OrderDependent);

    [Theory]
    [InlineData("The correct answer is B.")]
    [InlineData("Answer: C.")]
    [InlineData("The answer is C because the femur is longest.")]
    [InlineData("B is correct because the femur is longest.")]
    [InlineData("The answer is A. The femur is longest.")]
    [InlineData("The correct answer is C (the femur).")]
    [InlineData("The answer is B - the tibia is shorter.")]
    [InlineData("Surgery is the last option when rest fails.")]
    [InlineData("Option C is right: the femur is longest.")]
    [InlineData("The answer (A) is the femur.")]
    [InlineData("Choices B and D are shorter bones.")]
    [InlineData("The first option is wrong because the tibia is shorter.")]
    [InlineData("So the last answer can't be right.")]
    public void S3_2_3_AC5_Letter_in_reason_fails(string explanation) =>
        QuestionValidator.Validate(Valid(explanation: explanation), Retrieved).Defect
            .Should().Be(QuestionDefect.OrderDependent);

    [Theory]
    [InlineData("The correct answer is B cells, which make antibodies.")]
    [InlineData("Raised C-reactive protein marks inflammation.")]
    [InlineData("A raised D-dimer suggests a clot.")]
    [InlineData("C. difficile causes colitis after antibiotics.")]
    [InlineData("Answer: A femoral hernia lies below the inguinal ligament.")]
    [InlineData("Answer: A 45-year-old man has the classic signs.")]
    [InlineData("Metformin is the first choice for type 2 diabetes.")]
    [InlineData("Clindamycin is a second choice in penicillin allergy.")]
    [InlineData("The answer is vitamin D, which the passage names.")]
    [InlineData("To answer a question like this, compare lengths: the femur is longest.")]
    [InlineData("Vitamin D and calcium matter, but the femur is the longest bone.")]
    [InlineData("The first rib is short; the femur is the longest bone.")]
    public void S3_2_3_AC5_Plain_reason_passes(string explanation) =>
        QuestionValidator.Validate(Valid(explanation: explanation), Retrieved).IsValid
            .Should().BeTrue();

    [Theory]
    [InlineData("Hepatitis B and C")]
    [InlineData("Vitamins A, D, E and K")]
    [InlineData("Influenza A or B")]
    [InlineData("Hepatitis B only")]
    [InlineData("A and B cells")]
    [InlineData("D&C")]
    [InlineData("D/C")]
    [InlineData("DORA")]
    [InlineData("None")]
    [InlineData("Both bones")]
    [InlineData("Neither bone fuses before puberty")]
    public void S3_2_3_AC5_Plain_option_passes(string option) =>
        QuestionValidator.Validate(Valid(options: ["Femur", "Tibia", "Humerus", option]), Retrieved).IsValid
            .Should().BeTrue();
}
