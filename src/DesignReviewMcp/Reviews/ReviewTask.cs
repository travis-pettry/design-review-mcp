namespace DesignReviewMcp;

/// <param name="Instruction">What the reviewer is asked to do.</param>
/// <param name="Method">Extra review method for this kind of task, placed after the shared rules.</param>
/// <param name="Guides">Modern Web Guidance ids that always apply, in addition to any matching the focus.</param>
public sealed record ReviewTask(string Instruction, string Method = "", params string[] Guides)
{
    public static readonly ReviewTask Critique = new(
        "Critique the screenshot for visible defects and worthwhile improvements.",
        """
        There is no reference design, so work out the intended design from the screenshot itself. Before writing findings:
        1. Inventory every visible element and its exact text. Note which elements repeat a pattern (rows, fields, cards).
        2. Check completeness. Every value, input, icon and control should have a visible label or an obvious meaning, and
           every row should have the parts its layout implies. Treat a value without a label, an empty slot, or cut off text as
           a likely defect.
        3. Check for overlap. An element that intrudes into another row, breaks the width or edge shared by its siblings, or
           sits closer than the surrounding rhythm may be covering content. Report the visible evidence and say what appears
           to be covered or missing. State that this is inferred. Do not excuse it as a style choice.
        4. Trace shared left and right edges, widths and gaps. Report each element that departs from its siblings.
        5. Check text legibility, contrast of text and control boundaries, type hierarchy, line length and truncation.
        6. Check that the primary action is obvious, controls look interactive, and states do not rely on color alone.
        Report separate problems as separate findings, even when they share a location.
        Set severity by user impact, not by how easy the fix is:
        critical = blocks the main task or hides information needed to complete it safely;
        high = essential content is missing, covered, truncated or hard to read, or the primary action is unclear;
        medium = visibly broken alignment, spacing, grouping or consistency that does not hide content;
        low = polish or preference. Never rate probable missing or covered content as low.
        Any category with an open critical or high finding scores 6 or less. Do not invent defects to fill the list: if the
        screen is sound, return few or no findings and score it accordingly.
        When a web implementation reference is supplied, check the screenshot against each of its rules that can be judged
        visually. Base corrections on its recommended CSS or HTML technique and name the rule or WCAG criterion that applies.
        Ignore rules a screenshot cannot show, such as semantics, keyboard support or user preferences. Judge contrast by eye
        and say it appears to fail rather than quoting a measured ratio.
        """,
        "color", "typography", "css-layout");
}
