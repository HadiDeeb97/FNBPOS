namespace UniPos.Core.Menu;

/// <summary>Which items of an order wait for their turn, so the mains aren't made while the starters are being eaten.</summary>
public static class CourseRules
{
    /// <summary>
    /// Whether a new item of <paramref name="course"/> is held when the order is sent, unless the waiter says otherwise:
    /// when something of an earlier course goes first. An order of mains alone goes straight to the kitchen, and so does
    /// anything without a course (drinks).
    /// </summary>
    /// <param name="waiting">The courses of everything being sent now and of the items already on hold.</param>
    public static bool HoldByDefault(Course course, IEnumerable<Course> waiting) =>
        course != Course.None && waiting.Any(c => c != Course.None && c < course);
}
