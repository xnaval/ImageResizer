# Programació en c# i .NET Framework 4.8.1

La solució es treballa amb Visual Studio 2022 i .NET Framework 4.8.1.

## Instruccions

- Intenta mantenir l'estil de programació existent.
- Evita l'ús de variables genèriquesamb tipus implícit 'var'. Utiltza sempre els tiups explícits en comptes de 'var'.
- Posa comentaris en català a cada una de les classes, mètodes i propietats del projecte.
- Sempre hi ha d'haver com a mínim el <summary>, l'explicació de cada paràmetre i el valor de retorn. Si cal alguna explicació extra la poses en el <remarks>
- Agrupa els mètodes i propietats de les classes en diferents #region. Dins de cada @region han d'estar ordenats alfabèticament. Les diferents #region que has de crear són les dels diferents tipus d'elemenst que té la classe. Per exemple:
  - #region Private Constant/Read-Only Fields
  - #region Private Fields
  - #region Constructors
  - #region Private Properties
  - #region Private Static Methods
  - #region Private Methods
  - #region Public Properties
  - #region Public Methods
- Evita que els paràmetres dels constructors tinguin el mateix nom que variables locals o propietats. En cas de coincidència fes que el nom del paràmetre comenci per "p" minúscula seguit del nom proposat començant amb majúscula. Per exemple si una classe té una variable que es diu "format" i en el constructor volem passar-hi el paràmetre "format", farem que el paràmetre es digui "pFormat".

 