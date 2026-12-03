using HKMultiplayer.Session;

namespace HKMultiplayer.Tests;

/// <summary>Número de asignación de enemigos: qué traspaso vale en cada cambio de controlador.</summary>
public static partial class Program {
    private static void RunOwnershipEpochTests() {
        Run("Asignación: A→B→A→D rápido descarta el traspaso viejo de A", EpochDropsOldHandoverOfSameSender);
        Run("Asignación: el orden normal acepta el traspaso", EpochAcceptsNormalOrder);
        Run("Asignación: el desbordamiento sigue contando", EpochWrapsAround);
        Run("Asignación: un repartidor nuevo continúa la cuenta", EpochNewAssignerContinues);
        Run("Asignación: un reparto con número viejo se ignora y un reenvío no", EpochIgnoresStaleControl);
        Run("Asignación: sin números conocidos se acepta todo y el salto adelanta al resto", EpochUnknownAcceptsAll);
    }

    private static void EpochDropsOldHandoverOfSameSender() {
        // El dueño reparte: A (1), B (2), A (3), D (4). Cada PC lleva su propia cuenta.
        var owner = new OwnershipEpoch { Known = true, Current = 0 };
        var a = new OwnershipEpoch();
        var d = new OwnershipEpoch();
        var epochs = new uint[4];
        for (var i = 0; i < 4; i++) {
            epochs[i] = owner.Advance();
        }

        Assert(epochs[0] == 1 && epochs[3] == 4, "el dueño no cuenta de uno en uno");

        // A mueve el enemigo en la asignación 1 y lo deja al pasar a B: su traspaso lleva el 1
        a.Observe(epochs[0]);
        a.Observe(epochs[1]);
        var oldHandoverEpoch = a.Previous;
        Assert(a.PreviousKnown && oldHandoverEpoch == 1, "A no sabe en qué asignación lo movía");

        // A lo recupera (3) y D lo toma (4) con menos de 5 s: D solo conoce los cambios que le llegan
        a.Observe(epochs[2]);
        d.Observe(epochs[1]);
        d.Observe(epochs[2]);
        d.Observe(epochs[3]);
        Assert(!d.AcceptsHandover(true, oldHandoverEpoch), "D usó el traspaso viejo de A");
        // El de ahora (A lo movía en la asignación 3) sí vale
        a.Observe(epochs[3]);
        Assert(d.AcceptsHandover(a.PreviousKnown, a.Previous), "D descartó el traspaso bueno de A");
    }

    private static void EpochAcceptsNormalOrder() {
        var owner = new OwnershipEpoch { Known = true };
        var a = new OwnershipEpoch();
        var b = new OwnershipEpoch();
        var first = owner.Advance();
        a.Observe(first);
        b.Observe(first);
        var second = owner.Advance();
        a.Observe(second);
        b.Observe(second);
        Assert(b.AcceptsHandover(a.PreviousKnown, a.Previous), "no aceptó el traspaso normal de A a B");
        Assert(!b.AcceptsHandover(true, a.Previous + 1), "aceptó un traspaso de otra asignación");
    }

    private static void EpochWrapsAround() {
        var owner = new OwnershipEpoch { Known = true, Current = uint.MaxValue - 1 };
        var a = new OwnershipEpoch { Known = true, Current = uint.MaxValue - 1 };
        var b = new OwnershipEpoch { Known = true, Current = uint.MaxValue - 1 };
        var changes = new uint[4];
        for (var i = 0; i < changes.Length; i++) {
            changes[i] = owner.Advance();
        }

        // Pasa por MaxValue, 0, 1 y 2 sin que ninguno parezca viejo
        Assert(changes[1] == 0u && changes[3] == 2u, "el contador no dio la vuelta");
        for (var i = 0; i < changes.Length; i++) {
            Assert(a.Observe(changes[i]) == EpochVerdict.Newer, $"el {changes[i]} tras la vuelta no se vio como nuevo");
            b.Observe(changes[i]);
        }

        Assert(b.Contiguous && b.Previous == 1u, "la asignación anterior tras la vuelta no es la 1");
        Assert(b.AcceptsHandover(true, 1u) && !b.AcceptsHandover(true, uint.MaxValue), "el traspaso tras la vuelta no se juzgó bien");
        Assert(a.Observe(uint.MaxValue) == EpochVerdict.Stale, "un número de antes de la vuelta valió como nuevo");
        Assert(OwnershipEpoch.Compare(0u, uint.MaxValue) == 1 && OwnershipEpoch.Compare(uint.MaxValue, 0u) == -1,
            "la diferencia con signo no cruza el límite");
    }

    private static void EpochNewAssignerContinues() {
        // El dueño llegó al 5 y se va: el siguiente repartidor conocía el 5 por los reenvíos y sigue con el 6
        var oldOwner = new OwnershipEpoch { Known = true };
        var successor = new OwnershipEpoch();
        var watcher = new OwnershipEpoch();
        for (var i = 0; i < 5; i++) {
            var epoch = oldOwner.Advance();
            successor.Observe(epoch);
            watcher.Observe(epoch);
        }

        var next = successor.Advance();
        Assert(next == 6, $"el repartidor nuevo siguió con el {next}");
        Assert(watcher.Observe(next) == EpochVerdict.Newer, "el resto ignoró al repartidor nuevo");
        Assert(watcher.Contiguous && watcher.Previous == 5, "la cuenta del repartidor nuevo no encaja con la anterior");
    }

    private static void EpochIgnoresStaleControl() {
        var enemy = new OwnershipEpoch();
        Assert(enemy.Observe(7) == EpochVerdict.Newer, "no aceptó el primer número");
        Assert(enemy.Observe(8) == EpochVerdict.Newer, "no aceptó el siguiente");
        Assert(enemy.Observe(7) == EpochVerdict.Stale, "aceptó un número viejo");
        Assert(enemy.Observe(8) == EpochVerdict.Repeat, "un reenvío del reparto no se reconoció");
        Assert(enemy.Current == 8 && enemy.Previous == 7, "un mensaje viejo cambió el estado");
        // Se salta uno (no es seguro cuál fue la anterior): el traspaso se acepta, no se bloquea
        enemy.Observe(10);
        Assert(!enemy.Contiguous && enemy.AcceptsHandover(true, 3), "con un salto debía aceptar cualquier traspaso");
    }

    private static void EpochUnknownAcceptsAll() {
        // Quien llega sin saber nada: acepta cualquier traspaso
        var late = new OwnershipEpoch();
        Assert(late.AcceptsHandover(true, 12345), "sin números conocidos debía aceptar todo");
        late.Observe(9);
        Assert(late.AcceptsHandover(true, 12345), "tras su primer número aún no sabe cuál fue la anterior");

        // Un repartidor que no conoce ninguno salta por delante de lo que otros sepan, para no ser ignorado
        var others = new OwnershipEpoch();
        for (uint i = 1; i <= 50; i++) {
            others.Observe(i);
        }

        var blank = new OwnershipEpoch();
        var jump = blank.Advance();
        Assert(OwnershipEpoch.Compare(jump, others.Current) > 0, "el salto no supera lo que otros conocen");
        Assert(others.Observe(jump) == EpochVerdict.Newer, "se ignoró al repartidor sin cuenta");
        // El que deja el control sin saber su número lo dice: se acepta
        Assert(others.AcceptsHandover(false, 0), "un traspaso sin número debía aceptarse");
    }
}
