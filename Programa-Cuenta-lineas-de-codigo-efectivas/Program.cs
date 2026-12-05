using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;

namespace ContadorLOCPSP
{
    /// <summary>Parte del programa (clase, estructura o interfaz).</summary>
    public class ParteCodigo
    {
        /// <summary>Nombre de la clase, estructura o interfaz.</summary>
        public string Nombre { get; set; }

        /// <summary>Número de items (métodos y constructores) de la parte.</summary>
        public int Items { get; set; }

        /// <summary>Tamaño de la parte en LOC lógicas.</summary>
        public int Tamano { get; set; }
    }

    /// <summary>Resultado del conteo de un archivo fuente.</summary>
    public class ResultadoConteo
    {
        /// <summary>Total de LOC lógicas del archivo.</summary>
        public int Total { get; set; }

        /// <summary>LOC lógicas que no pertenecen a ninguna parte (using, namespace).</summary>
        public int FueraDePartes { get; set; }

        /// <summary>Partes encontradas en el archivo, en orden de aparición.</summary>
        public List<ParteCodigo> Partes { get; } = new List<ParteCodigo>();
    }

    /// <summary>Cuenta las líneas lógicas de código (LOC) de un archivo C#.</summary>
    public static class ContadorLOC
    {
        // Encabezados que inician una estructura de control (no son partes ni items).
        private static readonly Regex PatronControl = new Regex(@"^(?:if|else|for|foreach|while|switch|try|catch|finally|using|lock|do)\b");

        // Un '=' de asignación (no ==, !=, <=, >=, =>) o la palabra new indican un inicializador.
        private static readonly Regex PatronInicializador = new Regex(@"(?<![=!<>])=(?![=>])|\bnew\b");

        // Encabezado de clase, estructura, interfaz o enumeración.
        private static readonly Regex PatronParte = new Regex(@"\b(?:class|struct|interface|enum)\s+(\w+)");

        // Miembro sin bloque propio: método con cuerpo de expresión (=>) o declaración de interfaz.
        private static readonly Regex PatronMiembro = new Regex(@"^(?!(?:return|throw|new|yield|await|else|goto)\b)(?:[\w<>\[\],.?]+\s+)+\w+\(\)(?:\s*=>.*)?$");

        // Grupos de espacios y saltos de línea que se normalizan a un solo espacio.
        private static readonly Regex PatronEspacios = new Regex(@"\s+");

        /// <summary>Elimina comentarios (//, ///, /* */) y el contenido de cadenas y caracteres.</summary>
        /// <param name="codigo">Código fuente C# original.</param>
        /// <returns>Código sin comentarios y con las cadenas vacías; cadena vacía si la entrada es nula o vacía.</returns>
        public static string LimpiarCodigo(string codigo)
        {
            if (string.IsNullOrEmpty(codigo))
            {
                return string.Empty;
            }
            // Se recorre el texto una sola vez con tres casos especiales:
            //  1) comentario de línea (// y ///): se descarta hasta el salto de línea;
            //  2) comentario de bloque (/* */): se reemplaza por un espacio;
            //  3) cadena o carácter: se conserva solo la comilla de apertura y la de cierre.
            // Así, un ';', una llave o un paréntesis dentro de un comentario o una cadena no se cuenta.
            StringBuilder limpio = new StringBuilder();
            int i = 0;
            while (i < codigo.Length)
            {
                char actual = codigo[i];
                char siguiente = (i + 1 < codigo.Length) ? codigo[i + 1] : '\0';
                if (actual == '/' && siguiente == '/')
                {
                    // Comentario de línea: se omite hasta el salto de línea.
                    while (i < codigo.Length && codigo[i] != '\n')
                    {
                        i++;
                    }
                }
                else if (actual == '/' && siguiente == '*')
                {
                    // Comentario de bloque: se omite hasta el cierre.
                    int fin = codigo.IndexOf("*/", i + 2, StringComparison.Ordinal);
                    i = (fin < 0) ? codigo.Length : fin + 2;
                    limpio.Append(' ');
                }
                else if (actual == '"' || actual == '\'')
                {
                    // Cadena o carácter: se conservan solo las comillas de apertura y cierre.
                    // En cadenas normales la barra invertida escapa el carácter siguiente (por ejemplo \" ).
                    // En cadenas literales (@"...") la comilla se escapa duplicándola ("").
                    bool literalVerbatim = actual == '"' && i > 0 && (codigo[i - 1] == '@' || (i > 1 && codigo[i - 2] == '@' && codigo[i - 1] == '$'));
                    bool cerrado = false;
                    limpio.Append(actual);
                    i++;
                    while (i < codigo.Length && !cerrado)
                    {
                        if (codigo[i] == '\\' && !literalVerbatim)
                        {
                            i += 2;
                        }
                        else if (codigo[i] == actual && literalVerbatim && i + 1 < codigo.Length && codigo[i + 1] == actual)
                        {
                            i += 2;
                        }
                        else if (codigo[i] == actual)
                        {
                            cerrado = true;
                        }
                        else
                        {
                            i++;
                        }
                    }
                    limpio.Append(actual);
                    i++;
                }
                else
                {
                    limpio.Append(actual);
                    i++;
                }
            }
            return limpio.ToString();
        }

        /// <summary>Analiza el código y cuenta LOC lógicas totales, por parte e items.</summary>
        /// <param name="codigo">Código fuente C# original (con comentarios).</param>
        /// <returns>Total de LOC, LOC fuera de partes y la lista de partes con sus items y tamaño.</returns>
        public static ResultadoConteo Analizar(string codigo)
        {
            // Recorre el texto ya limpio carácter por carácter, sin analizador sintáctico complejo:
            //  - sentencia acumula el texto desde el último ';', '{' o '}' (sin lo que está entre paréntesis).
            //  - bloques guarda, por cada '{' abierta, la parte a la que pertenece (null = fuera de partes).
            //  - ';' suma 1 LOC; '{' clasifica el encabezado acumulado; '}' desapila el bloque.
            ResultadoConteo resultado = new ResultadoConteo();
            Stack<ParteCodigo> bloques = new Stack<ParteCodigo>();
            StringBuilder sentencia = new StringBuilder();
            int profundidadParentesis = 0;
            int profundidadInicializador = 0;
            foreach (char c in LimpiarCodigo(codigo))
            {
                if (c == '(' || c == '[')
                {
                    // Lo que está entre paréntesis o corchetes no se analiza: ahí el ';' no es fin de sentencia.
                    sentencia.Append(profundidadParentesis == 0 ? c.ToString() : string.Empty);
                    profundidadParentesis++;
                }
                else if (c == ')' || c == ']')
                {
                    profundidadParentesis = Math.Max(0, profundidadParentesis - 1);
                    sentencia.Append(profundidadParentesis == 0 ? c.ToString() : string.Empty);
                }
                else if (profundidadParentesis == 0)
                {
                    // texto es el encabezado o la sentencia acumulada, con los espacios normalizados.
                    string texto = PatronEspacios.Replace(sentencia.ToString(), " ").Trim();
                    if (c == '{' && (profundidadInicializador > 0 || PatronInicializador.IsMatch(texto)))
                    {
                        // Inicializador de arreglo, colección u objeto: toda la sentencia cuenta como 1 LOC.
                        profundidadInicializador++;
                        sentencia.Append(c);
                    }
                    else if (c == '{')
                    {
                        // Encabezado de clase, método, propiedad o estructura de control.
                        bloques.Push(ClasificarEncabezado(texto, bloques, resultado));
                        sentencia.Clear();
                    }
                    else if (c == '}' && profundidadInicializador > 0)
                    {
                        profundidadInicializador--;
                        sentencia.Append(c);
                    }
                    else if (c == '}')
                    {
                        // Fin de bloque: se desapila (la llave sola no cuenta como LOC).
                        if (bloques.Count > 0)
                        {
                            bloques.Pop();
                        }
                        sentencia.Clear();
                    }
                    else if (c == ';' && profundidadInicializador == 0)
                    {
                        // Fin de sentencia: suma 1 LOC. Las sentencias vacías (solo ';') no cuentan.
                        ParteCodigo parte = ParteActual(bloques);
                        if (texto.Length > 0)
                        {
                            SumarLinea(resultado, parte);
                        }
                        // Un método con cuerpo de expresión (=>) o una declaración de interfaz también es un item.
                        if (parte != null && PatronMiembro.IsMatch(texto))
                        {
                            parte.Items++;
                        }
                        sentencia.Clear();
                    }
                    else
                    {
                        sentencia.Append(c);
                    }
                }
            }
            return resultado;
        }

        /// <summary>Clasifica un encabezado de bloque, suma su LOC y devuelve la parte a la que pertenece el bloque.</summary>
        private static ParteCodigo ClasificarEncabezado(string encabezado, Stack<ParteCodigo> bloques, ResultadoConteo resultado)
        {
            // Orden de clasificación: bloque vacío, clase/estructura/interfaz, estructura de control,
            // método o constructor (tiene paréntesis) y, por último, propiedad, accesor o namespace.
            ParteCodigo parteActual = ParteActual(bloques);
            Match tipo = PatronParte.Match(encabezado);
            if (encabezado.Length == 0)
            {
                return parteActual;
            }
            if (tipo.Success && !encabezado.Contains("("))
            {
                // Clase, estructura o interfaz: inicia una nueva parte.
                ParteCodigo nueva = new ParteCodigo { Nombre = tipo.Groups[1].Value };
                resultado.Partes.Add(nueva);
                SumarLinea(resultado, nueva);
                return nueva;
            }
            SumarLinea(resultado, parteActual);
            if (parteActual != null && encabezado.Contains("(") && !PatronControl.IsMatch(encabezado))
            {
                // Método o constructor: suma un item a la parte.
                parteActual.Items++;
            }
            return parteActual;
        }

        /// <summary>Devuelve la parte que contiene el bloque actual, o null si está fuera de las partes.</summary>
        private static ParteCodigo ParteActual(Stack<ParteCodigo> bloques) => (bloques.Count > 0) ? bloques.Peek() : null;

        /// <summary>Suma una LOC lógica al total y a la parte indicada (o a "fuera de partes").</summary>
        private static void SumarLinea(ResultadoConteo resultado, ParteCodigo parte)
        {
            resultado.Total++;
            if (parte == null)
            {
                resultado.FueraDePartes++;
            }
            else
            {
                parte.Tamano++;
            }
        }

        /// <summary>Cuenta las líneas físicas del archivo (ignorando los saltos de línea finales).</summary>
        /// <param name="codigo">Texto del archivo; un archivo vacío tiene 0 líneas físicas.</param>
        /// <returns>Número de líneas físicas.</returns>
        public static int ContarLineasFisicas(string codigo) => string.IsNullOrEmpty(codigo) ? 0 : codigo.TrimEnd('\r', '\n').Split('\n').Length;
    }

    /// <summary>Punto de entrada: lee las rutas, cuenta e imprime la tabla de resultados.</summary>
    class Program
    {
        /// <summary>Recibe una o más rutas por argumento (o por consola) y muestra el conteo de cada archivo.</summary>
        /// <param name="args">Rutas de los archivos fuente a contar.</param>
        static void Main(string[] args)
        {
            // R1: las rutas llegan por argumento o, si no hay ninguna, se piden por consola.
            Console.OutputEncoding = Encoding.UTF8;
            List<string> rutas = new List<string>(args);
            if (rutas.Count == 0)
            {
                rutas.Add(PedirRuta());
            }
            foreach (string ruta in rutas)
            {
                // R7: un archivo inexistente produce un mensaje controlado y el programa continúa.
                try
                {
                    string codigo = File.ReadAllText(ruta);
                    MostrarResultado(ruta, ContadorLOC.ContarLineasFisicas(codigo), ContadorLOC.Analizar(codigo));
                }
                catch (Exception ex) when (ex is FileNotFoundException || ex is DirectoryNotFoundException)
                {
                    Console.WriteLine("Error en el conteo: No se encontró el archivo: " + ruta);
                }
                catch (Exception ex)
                {
                    Console.WriteLine("Error en el conteo: " + ex.Message);
                }
            }
        }

        /// <summary>Solicita la ruta del archivo fuente por consola.</summary>
        private static string PedirRuta()
        {
            Console.Write("Ingrese la ruta del archivo fuente C#: ");
            string ruta = Console.ReadLine();
            return (ruta ?? string.Empty).Trim().Trim('"');
        }

        /// <summary>Imprime la tabla Parte | Items | Tamaño y el total de LOC lógicas.</summary>
        /// <param name="ruta">Ruta del archivo contado.</param>
        /// <param name="lineasFisicas">Número de líneas físicas del archivo.</param>
        /// <param name="resultado">Resultado del conteo lógico.</param>
        private static void MostrarResultado(string ruta, int lineasFisicas, ResultadoConteo resultado)
        {
            Console.WriteLine();
            Console.WriteLine("Archivo: " + ruta + " | Líneas físicas: " + lineasFisicas + " | Partes: " + resultado.Partes.Count);
            Console.WriteLine("{0,-30} {1,6} {2,8}", "Parte", "Items", "Tamaño");
            foreach (ParteCodigo parte in resultado.Partes)
            {
                Console.WriteLine("{0,-30} {1,6} {2,8}", parte.Nombre, parte.Items, parte.Tamano);
            }
            Console.WriteLine("{0,-30} {1,6} {2,8}", "(fuera de partes)", "-", resultado.FueraDePartes);
            Console.WriteLine("{0,-30} {1,6} {2,8}", "TOTAL LOC lógicas", "", resultado.Total);
        }
    }
}
