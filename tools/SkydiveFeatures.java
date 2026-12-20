// Inventory desktop APIs and the primary Swift type table without running the app.
// @category Piloto
import ghidra.app.script.GhidraScript;
import ghidra.program.model.mem.MemoryBlock;
import ghidra.program.model.symbol.SymbolIterator;
import java.util.TreeSet;

public class SkydiveFeatures extends GhidraScript {
    public void run() throws Exception {
        MemoryBlock table = currentProgram.getMemory().getBlock(".sw5tymd");
        if (table != null) {
            int count = 0;
            for (long i = 0; i + 4 <= table.getSize(); i += 4)
                if (getInt(table.getStart().add(i)) != 0) count++;
            println("Swift primary nonzero entries = " + count);
        }
        TreeSet<String> names = new TreeSet<>();
        SymbolIterator symbols = currentProgram.getSymbolTable().getExternalSymbols();
        while (symbols.hasNext()) {
            String name = symbols.next().getName();
            if (name.matches(".*(LayeredWindow|WindowDisplayAffinity|SetWindowPos|GetCursorPos|SetCursorPos|SendInput|PostMessage|MonitorFrom|Dwm|DirectComposition|DComposition|DWrite|D2D1|GetDpiFor|PointerInfo|WindowFromPoint|RegisterHotKey).*"))
                names.add(name);
        }
        println("Desktop imports = " + names);
    }
}
