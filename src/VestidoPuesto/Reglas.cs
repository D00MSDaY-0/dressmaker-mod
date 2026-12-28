namespace VestidoPuesto
{
    /// Reglas de calce. La base vale para cualquier clienta y pose; cada clienta, y cada pose suya, hereda y cambia solo lo que su dibujo necesita.
    /// Nunca hay reglas por vestido: el juego puede traer vestidos nuevos.
    class Reglas
    {
        /// Cuantos pixeles mas abajo que en Rose normal queda la axila dibujada: de ahi salen las alturas del montaje.
        public virtual int Baja => 0;
        /// Las lineas internas del dibujo son marrones, no negras: bajo la manga se esconden igual que la tinta.
        public virtual bool LineasMarrones => false;
        /// Giro del codo (grados) desde el que la manga corta termina antes, para no pasar al otro tramo del brazo.
        public virtual float CodoDoblado => 50f;
        /// Medio ancho (px) del antebrazo cuando pasa por delante del brazo en un codo muy cerrado. 0: en esta pose eso no pasa.
        public virtual float Antebrazo => 0f;
        /// Desde donde (px a lo largo del brazo) el brazo de atras se dibuja delante del cuerpo y del vestido. Normalmente, desde el codo.
        public virtual float LejanoDelanteDesde(float codo) => codo - 12f;
        /// El borde de adentro del brazo de adelante lleva una linea hecha aqui. No, si el dibujo ya trae la suya.
        public virtual bool LineaBrazo => true;
        /// Sombra de contacto (0-1) donde el vestido toca la piel: escote, sisas. 0: sin ella.
        public virtual float Escote => 0f;

        /// La pose se llama Clienta_cara, como su archivo en poses/.
        public static Reglas Para(string pose)
        {
            switch (pose)
            {
                case "Rose_normal": return new RoseNormal();
                case "Rose_feliz": return new RoseFeliz();
                case "Rose_triste": return new RoseTriste();
                case "Prudence_normal": return new PrudenceNormal();
                case "Prudence_feliz": return new PrudenceFeliz();
                default: return new Reglas();
            }
        }
    }

    class Rose : Reglas { public override float Escote => .22f; }

    /// Brazos caidos, manos con el libro.
    class RoseNormal : Rose { }
    /// Las dos manos juntas en el pecho, delante del libro.
    class RoseFeliz : Rose { public override bool LineaBrazo => false; public override float Antebrazo => 46f; public override float LejanoDelanteDesde(float codo) => 90f; }   // el brazo de atras tambien queda delante del costado
    /// Un brazo cruzado sujeta el libro; la otra mano en la barbilla, con el codo muy doblado.
    class RoseTriste : Rose { public override bool LineaBrazo => false; public override float Antebrazo => 46f; }

    class Prudence : Reglas { public override bool LineasMarrones => true; }
    /// Mano en la cadera y el otro antebrazo levantado.
    class PrudenceNormal : Prudence { public override int Baja => 25; public override bool LineaBrazo => false; public override float Antebrazo => 46f; }   // cada brazo trae su linea y su antebrazo aparte
    /// La misma pose que la normal; cambia la cara.
    class PrudenceFeliz : PrudenceNormal { }
}
