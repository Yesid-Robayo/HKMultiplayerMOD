namespace HKMultiplayer.Session;

/// <summary>Qué hacer con un número de asignación que llega en un EnemyControl.</summary>
public enum EpochVerdict {
    /// <summary>Más nuevo que el conocido: es un cambio de controlador.</summary>
    Newer,

    /// <summary>El mismo que ya se conocía: es un reenvío del reparto (el dueño lo repite cada 2 s).</summary>
    Repeat,

    /// <summary>Más viejo que el conocido: se ignora.</summary>
    Stale
}

/// <summary>
/// Número de asignación de un enemigo: sube en uno cada vez que cambia quién lo mueve. Lo incrementa quien reparte (el
/// dueño de la sala, o el repartidor de los huérfanos) y viaja en el reparto. Quien deja el control manda en su traspaso
/// el número de la asignación en la que lo movía; quien lo toma solo usa el traspaso cuyo número es el de la asignación
/// anterior a la suya. Así un traspaso viejo del mismo remitente (A→B→A→D rápido) no vale aunque el remitente coincida.
/// Lógica pura, sin Unity, para probarla fuera del juego.
/// </summary>
public struct OwnershipEpoch {
    /// <summary>
    /// Salto del que reparte sin conocer ningún número (acaba de heredar el reparto sin haber recibido nada): lo deja por
    /// delante de lo que otros PCs puedan saber, para que su reparto no se ignore por viejo.
    /// </summary>
    public const uint UnknownJump = 1u << 16;

    /// <summary>Número de la asignación actual (solo vale si <see cref="Known"/>).</summary>
    public uint Current;

    public bool Known;

    /// <summary>Número de la asignación anterior a la actual, es decir, en la que movía el enemigo quien lo dejó.</summary>
    public uint Previous;

    public bool PreviousKnown;

    /// <summary>Si <see cref="Previous"/> es seguro la anterior inmediata (no se saltó ninguna asignación).</summary>
    public bool Contiguous;

    /// <summary>Diferencia con signo (estilo número de secuencia): positiva si <paramref name="a"/> es más nuevo que <paramref name="b"/>.</summary>
    public static int Compare(uint a, uint b) => unchecked((int) (a - b));

    /// <summary>
    /// Quien reparte estrena una asignación nueva (cambia el controlador) y devuelve su número. Sigue desde el más alto que
    /// conoce; si no conoce ninguno, da un salto.
    /// </summary>
    public uint Advance() {
        Previous = Current;
        PreviousKnown = Known;
        Contiguous = Known;
        Current = Known ? unchecked(Current + 1) : UnknownJump;
        Known = true;
        return Current;
    }

    /// <summary>Un número que llega de quien reparte. Solo cambia el estado si es más nuevo que el conocido.</summary>
    public EpochVerdict Observe(uint epoch) {
        if (Known) {
            var diff = Compare(epoch, Current);
            if (diff < 0) {
                return EpochVerdict.Stale;
            }

            if (diff == 0) {
                return EpochVerdict.Repeat;
            }

            Previous = Current;
            PreviousKnown = true;
            Contiguous = diff == 1;
        } else {
            Previous = 0;
            PreviousKnown = false;
            Contiguous = false;
        }

        Current = epoch;
        Known = true;
        return EpochVerdict.Newer;
    }

    /// <summary>Este PC ya no sabe cuál fue la asignación anterior (el cambio no encaja con lo que conocía).</summary>
    public void ForgetPrevious() {
        Contiguous = false;
    }

    /// <summary>
    /// Si un traspaso es el de la asignación anterior a la de este PC. Sin certeza de cuál fue esa (no se conoce, o se saltó
    /// alguna) o si el que lo envió no sabía su número, se acepta: no se queda bloqueado.
    /// </summary>
    public bool AcceptsHandover(bool epochKnown, uint epoch) =>
        !Contiguous || !epochKnown || epoch == Previous;
}
