// SPDX-License-Identifier: AGPL-3.0-only
namespace Endfield.CardGame;

// One display language for the UI, capture worker and decision tasks.
// Keep card tokens, protocol fields and recognition identifiers independent of it.
public static class UiText
{
    private static volatile bool _english;
    public static bool English { get => _english; set => _english = value; }
    public static string Tr(string chinese, string english) => English ? english : chinese;
}
