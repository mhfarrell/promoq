using Microsoft.Extensions.DependencyInjection;
using Microsoft.Playwright;
using ProMoq.Web.Documents;

namespace ProMoq.E2ETests;

/// <summary>
/// HANDOFF C2 (S2.3.1): the Library delete dialog by keyboard. Cancel has focus when it opens, Escape closes it without
/// deleting, and focus goes back to the row's Delete button (the dialog's own focus restore; the page only moves focus
/// to the list heading after a delete that removed the row). Each test seeds its own document.
/// </summary>
[Category("E2E")]
public sealed class DeleteDialogKeyboardTests : AppPageTest
{
    [Test]
    public async Task C2_CancelFocusedOnOpen()
    {
        await SeedDocumentAsync("c2-open.pdf", PageTexts("c2open", 1));

        await OpenDialogByKeyboardAsync("c2-open.pdf");

        await Expect(Page.GetByTestId("cancel-delete")).ToBeFocusedAsync();
    }

    [Test]
    public async Task C2_EscapeDeletesNothing()
    {
        var id = await SeedDocumentAsync("c2-escape.pdf", PageTexts("c2escape", 1));
        await OpenDialogByKeyboardAsync("c2-escape.pdf");

        await Page.Keyboard.PressAsync("Escape");

        await Expect(Page.GetByTestId("cancel-delete")).ToBeHiddenAsync();
        await Expect(Page.GetByTestId("delete-outcome")).ToBeEmptyAsync();
        await GotoInteractiveAsync("library");
        await Expect(Page.GetByRole(AriaRole.Heading, new() { Name = "c2-escape.pdf" })).ToBeVisibleAsync();
        await using var scope = App.Services.CreateAsyncScope();
        var docs = await scope.ServiceProvider.GetRequiredService<IDocumentLibrary>().ListAsync(CancellationToken.None);
        docs.Should().Contain(d => d.Id == id);
    }

    [Test]
    public async Task C2_EscapeReturnsFocus()
    {
        await SeedDocumentAsync("c2-focus.pdf", PageTexts("c2focus", 1));
        var delete = await OpenDialogByKeyboardAsync("c2-focus.pdf");

        await Page.Keyboard.PressAsync("Escape");

        await Expect(Page.GetByTestId("cancel-delete")).ToBeHiddenAsync();
        await Expect(delete).ToBeFocusedAsync();
    }

    /// <summary>Focuses the named document's Delete button and presses Enter; returns that button.</summary>
    private async Task<ILocator> OpenDialogByKeyboardAsync(string name)
    {
        await GotoInteractiveAsync("library");
        var row = Page.GetByTestId("document").Filter(new() { Has = Page.GetByRole(AriaRole.Heading, new() { Name = name }) });
        var delete = row.GetByTestId("delete");
        await delete.FocusAsync();
        await Expect(delete).ToBeFocusedAsync();
        await Page.Keyboard.PressAsync("Enter");
        await Expect(Page.GetByTestId("delete-name")).ToHaveTextAsync(name);
        await Expect(Page.GetByTestId("cancel-delete")).ToBeVisibleAsync();
        return delete;
    }
}
