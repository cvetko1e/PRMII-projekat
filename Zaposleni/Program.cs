using System;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Text;

namespace Zaposleni
{
    class Program
    {
        const string SERVER_IP = "127.0.0.1";
        const int UDP_PORT = 51000;
        const int BUFFER_SIZE = 8192;
        const int UDP_CEKANJE = 5000; // milisekunde

        static string korisnickoIme;
        static Socket udpUticnica;

        static void Main(string[] args)
        {
            korisnickoIme = UcitajKorisnickoIme(args);
            Console.WriteLine("Zaposleni: {0}", korisnickoIme);

            udpUticnica = new Socket(AddressFamily.InterNetwork, SocketType.Dgram, ProtocolType.Udp);
            // UDP je nepouzdan, pa se na odgovor ne ceka beskonacno
            udpUticnica.ReceiveTimeout = UDP_CEKANJE;

            try
            {
                PrijaviSe();
            }
            catch (SocketException ex)
            {
                Console.WriteLine("Greska u komunikaciji sa serverom: {0}", ex.Message);
            }

            udpUticnica.Close();

            Console.WriteLine("Pritisnite Enter za izlaz.");
            Console.ReadLine();
        }

        // Ime se unosi samo pri prvom pokretanju. Argument bira fajl, za vise zaposlenih na istom racunaru.
        static string UcitajKorisnickoIme(string[] args)
        {
            string broj = args.Length > 0 ? args[0] : "";
            string putanja = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "korisnik" + broj + ".txt");

            if (File.Exists(putanja))
            {
                string sacuvano = File.ReadAllText(putanja).Trim();
                if (sacuvano != "")
                    return sacuvano;
            }

            string ime = UnesiTekst("Unesite korisnicko ime: ");
            File.WriteAllText(putanja, ime);
            return ime;
        }

        // UDP prijava, server odgovara podacima o TCP uticnici
        static void PrijaviSe()
        {
            IPEndPoint serverUdpAdresa = new IPEndPoint(IPAddress.Parse(SERVER_IP), UDP_PORT);
            byte[] prijava = Encoding.UTF8.GetBytes("ZAPOSLENI:" + korisnickoIme);
            udpUticnica.SendTo(prijava, 0, prijava.Length, SocketFlags.None, serverUdpAdresa);

            byte[] bafer = new byte[BUFFER_SIZE];
            EndPoint posiljalac = new IPEndPoint(IPAddress.Any, 0);
            int brojBajtova = udpUticnica.ReceiveFrom(bafer, ref posiljalac);
            string odgovor = Encoding.UTF8.GetString(bafer, 0, brojBajtova);

            if (odgovor.StartsWith("GRESKA"))
                Console.WriteLine(odgovor);
            else
                Console.WriteLine("TCP uticnica servera: {0}", odgovor);
        }

        static string UnesiTekst(string opis)
        {
            while (true)
            {
                Console.Write(opis);
                string tekst = (Console.ReadLine() ?? "").Trim();
                // Dvotacka razdvaja delove poruke, pa ne sme da bude u tekstu
                if (tekst != "" && !tekst.Contains(":"))
                    return tekst;
                Console.WriteLine("Unos ne sme da bude prazan niti da sadrzi dvotacku.");
            }
        }
    }
}
