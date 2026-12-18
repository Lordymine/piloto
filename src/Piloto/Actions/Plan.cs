// One converted step of a validated batch, as the executor runs it.
namespace Piloto.Actions;
/// <summary>
/// Legacy step in Portuguese ("abrir", "clicar", "rolar"…) that the review panel, the local commands and the old execution
/// still use; <c>value</c> is the text, x/y/w/h in 0–1000 (y is the scroll amount in "rolar" and the seconds in "gravar").
/// </summary>
record Plan(string action, string value, int x, int y, int w = 0, int h = 0);
