using System.Globalization;
using TomasAI.IFM.Domain.MarketData.Shared;
using TomasAI.IFM.UI.Net.Contracts;
using TomasAI.IFM.Domain.MarketData.Shared.ViewModels;
using TomasAI.IFM.UI.Net.ViewModels.MarketData;
using TomasAI.IFM.UI.Net.Models;
using TomasAI.IFM.UI.Net.Models.Reference;

namespace TomasAI.IFM.UI.Net.Views.MarketData;

/// <summary>
/// Represents a user control for managing futures option contracts, including adding, editing,  and removing contracts.
/// This control provides a user interface for interacting with  <see cref="FuturesOptionContractEditorViewModel"/> to
/// perform operations on futures option contracts.
/// </summary>
/// <remarks>This control is designed to handle futures option contract data, including loading contract details, 
/// managing lookup types (e.g., option types, security types, currencies, exchanges, multipliers),  and providing user
/// interaction for adding, changing, and removing contracts.  It implements <see cref="IControlCommand"/> and <see
/// cref="IFormControl"/> to integrate with  application workflows and lifecycle management.  The control uses a view
/// model (<see cref="FuturesOptionContractEditorViewModel"/>) to handle  data operations and provides feedback to the
/// user through UI elements such as combo boxes,  text fields, and lists.</remarks>
public partial class FuturesOptionContractEditorControl
    : DarkTradingView, IControlCommand, IAsyncFormControl
{
    readonly FuturesOptionContractEditorViewModel _viewModel;
    readonly MarketDataViewModel _mktDataViewModel;
    EditMode _editMode;
    int _lastContractIndex;
    // UI-thread-only, bounded independently of the number of loaded contract pages.
    readonly ListViewItem?[] _rowCache = new ListViewItem?[128];
    readonly int[] _rowIndices = new int[128];
    IReadOnlyList<FuturesOptionContractReadModel>? _rowSequence;
    string? _originalContractId;
    Action<bool>? _dataLoaded;
    Action<bool>? _addAction;
    Action<bool>? _changeAction;
    bool _isBinding;
    bool _pagingQueued;
    bool _pageFailed;
    bool _closing;
    int SelectedContractIndex => lstFuturesOptionContractIds.SelectedIndices.Count == 0
        ? -1 : lstFuturesOptionContractIds.SelectedIndices[0];


    /// <summary>
    /// Initializes a new instance of the <see cref="FuturesOptionContractEditorControl"/> class.
    /// </summary>
    /// <param name="viewModel">The view model that provides data and logic for the futures option contract editor.</param>
    public FuturesOptionContractEditorControl(FuturesOptionContractEditorViewModel viewModel, MarketDataViewModel mktDataViewModel)
    {
        InitializeComponent();
        MarketDataTypography.Apply(this);
        MarketDataInputPalette.Apply(this);
        _viewModel = viewModel;
        _mktDataViewModel = mktDataViewModel;
        InitializeProviderSelection();
        _editMode = EditMode.View;
        lstFuturesOptionContractIds.VirtualMode = true;
        lstFuturesOptionContractIds.View = View.Details;
        lstFuturesOptionContractIds.HeaderStyle = ColumnHeaderStyle.None;
        lstFuturesOptionContractIds.FullRowSelect = true;
        lstFuturesOptionContractIds.MultiSelect = false;
        lstFuturesOptionContractIds.HideSelection = false;
        lstFuturesOptionContractIds.Columns.Add("Contract", Math.Max(1, lstFuturesOptionContractIds.ClientSize.Width - 4));
        lstFuturesOptionContractIds.Resize += (_, _) =>
            lstFuturesOptionContractIds.Columns[0].Width = Math.Max(1, lstFuturesOptionContractIds.ClientSize.Width - 4);
        lstFuturesOptionContractIds.RetrieveVirtualItem += (_, e) =>
        {
            var contract = _viewModel.GetFuturesOptionContract(e.ItemIndex);
            e.Item = GetCachedRow(e.ItemIndex, contract?.ContractId ?? (_pageFailed ? "Retry loading (double-click)" : "Loading more..."));
            if (e.ItemIndex >= _viewModel.FuturesOptionContracts.Count - 20) QueueNextPage();
        };
        lstFuturesOptionContractIds.CacheVirtualItems += (_, e) =>
        {
            if (e.EndIndex >= _viewModel.FuturesOptionContracts.Count - 20) QueueNextPage();
        };
        lstFuturesOptionContractIds.ItemActivate += (_, _) =>
        {
            if (SelectedContractIndex == _viewModel.FuturesOptionContracts.Count)
            {
                _pageFailed = false;
                QueueNextPage();
            }
        };
        var menu = new ContextMenuStrip();
        var refresh = menu.Items.Add("Refresh");
        refresh.Click += async (_, _) =>
        {
            if (_editMode == EditMode.View && !_closing) await ReloadContractsAsync();
        };
        menu.Opening += (_, _) => refresh.Enabled = _editMode == EditMode.View && !_viewModel.LoadContractsOperation.IsRunning;
        lstFuturesOptionContractIds.ContextMenuStrip = menu;
        components?.Add(menu);
        DarkTradingTheme.Apply(menu);
    }

    ListViewItem GetCachedRow(int index, string text)
    {
        // Loading/restarting a page replaces the viewmodel's immutable row sequence.
        if (!ReferenceEquals(_rowSequence, _viewModel.FuturesOptionContracts))
        {
            Array.Clear(_rowCache);
            _rowSequence = _viewModel.FuturesOptionContracts;
        }

        var slot = index % _rowCache.Length;
        if (_rowCache[slot] is { } existing && _rowIndices[slot] == index && existing.Text == text)
            return existing;

        // The text check also refreshes the loading/retry sentinel without a page change.
        _rowIndices[slot] = index;
        return _rowCache[slot] = new ListViewItem(text);
    }

    /// <summary>
    /// Gets a value indicating whether the "Remove" action can be performed.
    /// </summary>
    public bool CanChangeRemove
        => _viewModel.GetFuturesOptionContract(SelectedContractIndex) is not null;

    /// <summary>
    /// Gets a value indicating whether the current instance supports importing data.
    /// </summary>
    public bool CanImport
        => false;

    /// <summary>
    /// Initializes and loads the necessary data and configurations for the control command.
    /// </summary>
    /// <remarks>This method sets up the control in view mode, initializes event handlers for various
    /// operations (e.g., adding, changing, or removing futures option contracts), and loads lookup data such as option
    /// types, security types, currencies, exchanges, and multipliers. It also manages UI updates such as wait
    /// indicators and error messages.</remarks>
    /// <param name="appRoot">The application root object that provides access to application-level services and resources.</param>
    /// <param name="dataLoaded">A callback action that is invoked with a <see langword="true"/> value when the data has been successfully
    /// loaded.</param>
    void IControlCommand.Load(IAppRoot appRoot, Action<bool> dataLoaded)
    {
        _editMode = EditMode.View;
        _dataLoaded = dataLoaded;
        UiExceptionReporter.Observe(LoadEditorAsync(), nameof(LoadEditorAsync), this);
    }

    /// <summary>
    /// Unloads the control and stops any active listeners associated with it.
    /// </summary>
    /// <remarks>This method is typically used to release resources or stop background operations  when the
    /// control is no longer needed. Ensure that any dependent operations are  completed before calling this
    /// method.</remarks>
    void IControlCommand.Unload()
    {
        UiExceptionReporter.Observe(((IAsyncFormControl)this).CloseAsync(), nameof(IAsyncFormControl.CloseAsync), this);
    }

    /// <summary>
    /// Adds a new futures option contract or prepares the form for adding a new contract, depending on the current edit
    /// mode.
    /// </summary>
    /// <remarks>In "View" mode, this method prepares the form for adding a new contract by enabling input
    /// fields and resetting their values. In "Add" mode, it validates the input, generates a contract ID, and adds the
    /// contract to the system. If the input is invalid, an error message is displayed.</remarks>
    /// <param name="addAction">An action to be executed after the operation. The parameter passed to the action indicates whether the operation
    /// was successful.</param>
    public void Add(Action<bool> addAction)
    {
        if (_viewModel.AddOperation.IsRunning)
            return;
        _addAction = addAction;
        switch (_editMode)
        {
            case EditMode.View:
                _providerReference = null;
                txtDescription.ReadOnly = false;
                txtDescription.Enabled = true;
                dtmContractMonth.Value = EasternTime.GetNow(TimeProvider.System);
                dtmContractMonth.Enabled = true;
                txtStrikePrice.Text = string.Empty;
                txtStrikePrice.Enabled = true;
                ddlOptionType.SelectedIndex = 0;
                ddlOptionType.Enabled = true;
                ddlSecurityType.SelectedIndex = 0;
                ddlSecurityType.Enabled = true;
                ddlCurrency.SelectedIndex = 0;
                ddlCurrency.Enabled = true;
                ddlExchange.SelectedIndex = 0;
                ddlExchange.Enabled = true;
                ddlMultiplier.SelectedIndex = 0;
                ddlMultiplier.Enabled = true;
                ddlSymbol.Enabled = true;
                SetLocalSymbol(DateOnly.FromDateTime(dtmContractMonth.Value));
                txtContractId.Text = string.Empty;
                txtDescription.Text = string.Empty;
                _lastContractIndex = SelectedContractIndex;
                lstFuturesOptionContractIds.Enabled = false;
                _editMode = EditMode.Add;
                addAction(false);
                break;
            case EditMode.Add:
                if (_providerReference is { } imported)
                {
                    var value = imported with { Description = txtDescription.Text };
                    _viewModel.PrepareAdd(value);
                    UiExceptionReporter.Observe(AddPreparedContractAsync(value.ContractId), nameof(AddPreparedContractAsync), this);
                    break;
                }
                if (FuturesOptionContractId.TryParseStrike(txtStrikePrice.Text.AsSpan(), out var strikePrice))
                {
                    var symbol = _viewModel.GetSymbol(ddlSymbol.SelectedIndex).ShortCode;
                    var optionType = _viewModel.GetOptionType(ddlOptionType.SelectedIndex).ShortCode.Substring(0, 1);
                    txtContractId.Text = FuturesOptionContractId.Create(symbol,
                        DateOnly.FromDateTime(dtmContractMonth.Value),
                        optionType == "C" ? OptionType.Call : OptionType.Put, strikePrice);
                    var futuresOptionContract = new FuturesOptionContractReadModel
                    (
                        contractId: txtContractId.Text,
                        symbol: symbol,
                        localSymbol: txtLocalSymbol.Text,
                        securityType: _viewModel.GetSecurityType(ddlSecurityType.SelectedIndex).ShortCode,
                        currency: _viewModel.GetCurrency(ddlCurrency.SelectedIndex).ShortCode,
                        exchange: _viewModel.GetExchange(ddlExchange.SelectedIndex).ShortCode,
                        multiplier: _viewModel.GetMultiplier(ddlMultiplier.SelectedIndex).ShortCode,
                        contractMonth: DateOnly.FromDateTime(dtmContractMonth.Value),
                        optionType: _viewModel.GetOptionType(ddlOptionType.SelectedIndex).ShortCode,
                        strikePrice: global::TomasAI.IFM.Shared.AlgoMath.DecimalCompatibility.ToDouble(strikePrice),
                        description: txtDescription.Text
                    )
                    { StrikePriceDecimal = strikePrice };
                    _viewModel.PrepareAdd(futuresOptionContract);
                    UiExceptionReporter.Observe(AddPreparedContractAsync(futuresOptionContract.ContractId), nameof(AddPreparedContractAsync), this);
                }
                else
                    MessageBox.Show("Invalid StrikePrice entered", "System Error", MessageBoxButtons.OK, MessageBoxIcon.Error);
                break;
        }

    }

    /// <summary>
    /// Attempts to close the current operation and invokes the specified callback with the result.
    /// </summary>
    /// <param name="closeAction">A callback action that is invoked with a <see langword="true"/> value if there are items in the  futures option
    /// contract list; otherwise, <see langword="false"/>.</param>
    /// <returns><see langword="true"/> if the operation is already in a view mode and no further action is required;  otherwise,
    /// <see langword="false"/>.</returns>
    public bool Close(Action<bool> closeAction)
    {
        switch (_editMode)
        {
            case EditMode.Add:
            case EditMode.Change:
                ShowSelectedFuturesOptionContract(_lastContractIndex);
                _editMode = EditMode.View;
                closeAction(_viewModel.GetFuturesOptionContract(SelectedContractIndex) is not null);
                lstFuturesOptionContractIds.Enabled = true;
                return false;
        }
        return true;
    }

    /// <summary>
    /// Modifies the state of the application based on the current edit mode and performs the specified action.
    /// </summary>
    /// <remarks>This method transitions between different edit modes, enabling or disabling UI elements     
    /// and updating the contract details as necessary. The behavior of the method depends on the      current edit
    /// mode:     <list type="bullet">     <item>     <description>     In <see cref="EditMode.View"/>, the method
    /// enables editing of contract-related fields      and prepares the application for changes.     </description>    
    /// </item>     <item>     <description>     In <see cref="EditMode.Change"/>, the method validates and updates the
    /// contract details      and invokes the provided <paramref name="changeAction"/> delegate.     </description>    
    /// </item>     </list>     If the strike price is invalid during the <see cref="EditMode.Change"/> state, an error 
    /// message is displayed to the user.</remarks>
    /// <param name="changeAction">An <see cref="Action{T}"/> delegate that is invoked with a <see langword="false"/> value      to indicate the
    /// completion of the state change operation.</param>
    public void Change(Action<bool> changeAction)
    {
        if (_viewModel.ChangeOperation.IsRunning)
            return;
        _changeAction = changeAction;
        switch (_editMode)
        {
            case EditMode.View:
                txtDescription.ReadOnly = false;
                txtDescription.Enabled = true;
                dtmContractMonth.Enabled = true;
                txtStrikePrice.Enabled = true;
                ddlOptionType.Enabled = true;
                ddlSecurityType.Enabled = true;
                ddlCurrency.Enabled = true;
                ddlExchange.Enabled = true;
                ddlMultiplier.Enabled = true;
                ddlSymbol.Enabled = true;
                txtLocalSymbol.Enabled = true;
                _lastContractIndex = SelectedContractIndex;
                _originalContractId = _viewModel.GetFuturesOptionContract(SelectedContractIndex)?.ContractId;
                _providerReference = _viewModel.GetFuturesOptionContract(SelectedContractIndex) is { SchemaVersion: > 0 } current ? current : null;
                if (_providerReference is not null)
                    ddlSecurityType.Enabled = ddlCurrency.Enabled = ddlExchange.Enabled = ddlMultiplier.Enabled = txtLocalSymbol.Enabled = false;
                dtmContractMonth.Enabled = false;
                txtStrikePrice.Enabled = false;
                ddlOptionType.Enabled = false;
                ddlSymbol.Enabled = false;
                _editMode = EditMode.Change;
                changeAction(false);
                lstFuturesOptionContractIds.Enabled = false;
                break;
            case EditMode.Change:
                if (_providerReference is { } imported)
                {
                    var value = imported with { Description = txtDescription.Text };
                    _viewModel.PrepareChange(_originalContractId!, value);
                    UiExceptionReporter.Observe(ChangePreparedContractAsync(value.ContractId), nameof(ChangePreparedContractAsync), this);
                    break;
                }
                if (FuturesOptionContractId.TryParseStrike(txtStrikePrice.Text.AsSpan(), out var strikePrice))
                {
                    var symbol = _viewModel.GetSymbol(ddlSymbol.SelectedIndex).ShortCode;
                    var original = _viewModel.GetFuturesOptionContract(_lastContractIndex);
                    if (original is null) break;
                    if (original.Symbol != symbol || original.ContractMonth != DateOnly.FromDateTime(dtmContractMonth.Value)
                        || original.OptionType != _viewModel.GetOptionType(ddlOptionType.SelectedIndex).ShortCode
                        || original.GetExactStrikePrice() != strikePrice)
                    {
                        MessageBox.Show("Contract identity cannot be changed. Add a new contract instead.",
                            "Contract identity", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                        break;
                    }
                    txtContractId.Text = original.ContractId;
                    var futuresOptionContract = original with
                    {
                        LocalSymbol = txtLocalSymbol.Text,
                        SecurityType = _viewModel.GetSecurityType(ddlSecurityType.SelectedIndex).ShortCode,
                        Currency = _viewModel.GetCurrency(ddlCurrency.SelectedIndex).ShortCode,
                        Exchange = _viewModel.GetExchange(ddlExchange.SelectedIndex).ShortCode,
                        Multiplier = _viewModel.GetMultiplier(ddlMultiplier.SelectedIndex).ShortCode,
                        StrikePriceDecimal = strikePrice,
                        Description = txtDescription.Text
                    };
                    _viewModel.PrepareChange(_originalContractId!, futuresOptionContract);
                    UiExceptionReporter.Observe(ChangePreparedContractAsync(futuresOptionContract.ContractId), nameof(ChangePreparedContractAsync), this);
                }
                else
                    MessageBox.Show("Invalid StrikePrice entered", "System Error", MessageBoxButtons.OK, MessageBoxIcon.Error);
                break;
        }
    }

    /// <summary>
    /// Removes the selected futures option contract after user confirmation.
    /// </summary>
    /// <remarks>This method retrieves the contract ID of the currently selected futures option contract  and
    /// prompts the user for confirmation before removing it. If the user confirms, the contract  is removed from the
    /// underlying data source.</remarks>
    public void Remove()
    {
        if (_viewModel.RemoveOperation.IsRunning)
            return;
        var contract = _viewModel.GetFuturesOptionContract(SelectedContractIndex);
        if (contract is not null)
        {
            if (MessageBox.Show($"Are you sure you want to remove Futures Option Contract: {contract.ContractId} ?", "Remove Futures Option Contract", MessageBoxButtons.YesNo) == DialogResult.Yes)
            {
                _viewModel.PrepareRemove(contract);
                UiExceptionReporter.Observe(RemovePreparedContractAsync(), nameof(RemovePreparedContractAsync), this);
            }
        }
    }

    async Task LoadEditorAsync()
        => await ExecuteOperationAsync(_viewModel.LoadOperation, () =>
        {
            _isBinding = true;
            try
            {
                BindLookup(ddlOptionType, _viewModel.OptionTypes);
                BindLookup(ddlSecurityType, _viewModel.SecurityTypes);
                BindLookup(ddlCurrency, _viewModel.Currencies);
                BindLookup(ddlExchange, _viewModel.Exchanges);
                BindLookup(ddlMultiplier, _viewModel.Multipliers);
                BindLookup(ddlSymbol, _viewModel.Symbols);
            }
            finally
            {
                _isBinding = false;
            }
            BindFuturesOptionContractIds();
        });

    async Task ReloadContractsAsync()
    {
        var selectedId = _viewModel.GetFuturesOptionContract(SelectedContractIndex)?.ContractId;
        await ExecuteOperationAsync(_viewModel.LoadContractsOperation, () => BindFuturesOptionContractIds(selectedId));
    }

    async Task AddPreparedContractAsync(string contractId)
        => await ExecuteOperationAsync(_viewModel.AddOperation, () =>
        {
            _editMode = EditMode.View;
            BindFuturesOptionContractIds(contractId);
            _addAction?.Invoke(true);
        });

    async Task ChangePreparedContractAsync(string contractId)
        => await ExecuteOperationAsync(_viewModel.ChangeOperation, () =>
        {
            _editMode = EditMode.View;
            BindFuturesOptionContractIds(contractId);
            _changeAction?.Invoke(true);
        });

    async Task RemovePreparedContractAsync()
        => await ExecuteOperationAsync(_viewModel.RemoveOperation, () =>
        {
            _editMode = EditMode.View;
            BindFuturesOptionContractIds();
        });

    async Task ExecuteOperationAsync(IAsyncOperation operation, Action onCompleted)
    {
        SetBusy(true);
        try
        {
            await operation.ExecuteAsync();
            if (_closing || IsDisposed) return;
            var savedId = ReferenceEquals(operation, _viewModel.AddOperation) || ReferenceEquals(operation, _viewModel.ChangeOperation)
                ? txtContractId.Text : null;
            if (!string.IsNullOrEmpty(savedId)) await _viewModel.EnsureContractLoadedAsync(savedId);
            if (_closing || IsDisposed) return;
            onCompleted();
        }
        catch (OperationCanceledException) { }
        catch (Exception exception)
        {
            if (_closing || IsDisposed) return;
            MessageBox.Show(
                text: exception.Message,
                caption: "Futures Option Contract Editor Error",
                buttons: MessageBoxButtons.OK,
                icon: MessageBoxIcon.Error);
        }
        finally
        {
            if (!_closing && !IsDisposed) SetBusy(false);
        }
    }

    void SetBusy(bool isBusy)
    {
        Cursor = isBusy ? Cursors.WaitCursor : Cursors.Default;
        _mktDataViewModel.SetEditorBusy(isBusy);
        lstFuturesOptionContractIds.Enabled = !isBusy;
        tlpFuturesOptionContract.Enabled = !isBusy;
    }

    static void BindLookup(
        ComboBox comboBox,
        IReadOnlyList<LookupTypeUiModel> values)
    {
        comboBox.DataSource = null;
        comboBox.DisplayMember = nameof(LookupTypeUiModel.Description);
        comboBox.DataSource = values.ToArray();
        comboBox.SelectedIndex = values.Count > 0 ? 0 : -1;
    }

    /// <summary>
    /// Binds the current observable option-contract snapshot to the contract ID list.
    /// </summary>
    /// <remarks>This method retrieves the futures option contracts associated with the currently selected
    /// symbol in the dropdown list  and populates the contract ID list control. If a valid <paramref
    /// name="contractId"/> is provided and exists in the  retrieved list, it will be preselected.</remarks>
    /// <param name="contractId">An optional contract ID to preselect in the list. If the specified contract ID is found in the list, it will be
    /// selected;  otherwise, the first item in the list will be selected by default.</param>
    void BindFuturesOptionContractIds(string? contractId = null)
    {
        _pageFailed = false;
        _isBinding = true;
        try
        {
            lstFuturesOptionContractIds.SelectedIndices.Clear();
            UpdateVirtualCount();
            var selectedIndex = string.IsNullOrEmpty(contractId) ? 0
                : _viewModel.FuturesOptionContracts.ToList().FindIndex(c => c.ContractId == contractId);
            if (_viewModel.FuturesOptionContracts.Count > 0)
            {
                selectedIndex = Math.Max(0, selectedIndex);
                lstFuturesOptionContractIds.SelectedIndices.Add(selectedIndex);
                lstFuturesOptionContractIds.EnsureVisible(selectedIndex);
                ShowSelectedFuturesOptionContract(selectedIndex);
            }
            else
            {
                txtContractId.Clear();
                txtDescription.Clear();
            }
        }
        finally { _isBinding = false; }
        _dataLoaded?.Invoke(CanChangeRemove);
    }

    void UpdateVirtualCount()
    {
        lstFuturesOptionContractIds.VirtualListSize = _viewModel.FuturesOptionContracts.Count + (_viewModel.HasMoreContracts ? 1 : 0);
        lstFuturesOptionContractIds.Invalidate();
    }

    void QueueNextPage()
    {
        if (_closing || IsDisposed || _isBinding || _pagingQueued || _pageFailed || _editMode != EditMode.View
            || !_viewModel.LoadMoreOperation.CanExecute || !IsHandleCreated) return;
        _pagingQueued = true;
        BeginInvoke((Action)(async () =>
        {
            try
            {
                if (_closing || _editMode != EditMode.View) return;
                var selectedId = _viewModel.GetFuturesOptionContract(SelectedContractIndex)?.ContractId;
                await _viewModel.LoadMoreOperation.ExecuteAsync();
                if (_closing || IsDisposed) return;
                UpdateVirtualCount();
                // A restarted cursor can replace the cached sequence; retain identity, not an old index.
                var index = _viewModel.FuturesOptionContracts.ToList().FindIndex(c => c.ContractId == selectedId);
                _isBinding = true;
                lstFuturesOptionContractIds.SelectedIndices.Clear();
                if (index >= 0) lstFuturesOptionContractIds.SelectedIndices.Add(index);
                _isBinding = false;
                _dataLoaded?.Invoke(CanChangeRemove);
            }
            catch (OperationCanceledException) { }
            catch (Exception)
            {
                _pageFailed = true;
            }
            finally
            {
                _pagingQueued = false;
                _isBinding = false;
                if (!_closing && !IsDisposed) lstFuturesOptionContractIds.Invalidate();
            }
        }));
    }

    /// <summary>
    /// Displays the details of the selected futures option contract in the user interface.
    /// </summary>
    /// <remarks>This method retrieves the futures option contract corresponding to the specified index and
    /// populates various UI fields with its details. If no contract is found for the given index, the method exits
    /// without making any changes. The UI fields are updated to reflect the contract's properties and are set to a
    /// read-only state where applicable.</remarks>
    /// <param name="selectedIndex">The zero-based index of the selected futures option contract in the data source.</param>
    void ShowSelectedFuturesOptionContract(int selectedIndex, FuturesOptionContractReadModel? imported = null)
    {
        var foc = imported ?? _viewModel.GetFuturesOptionContract(selectedIndex);
        if (foc is null)
            return;
        txtContractId.ReadOnly = false;
        txtContractId.Text = foc.ContractId;
        txtContractId.ReadOnly = true;
        txtDescription.ReadOnly = false;
        txtDescription.Text = foc.Description ?? string.Empty;
        txtDescription.ReadOnly = true;
        dtmContractMonth.Value = foc.ContractMonth.ToDateTime(TimeOnly.MinValue);
        dtmContractMonth.Enabled = false;
        txtStrikePrice.Text = foc.GetExactStrikePrice().ToString("0.############################", CultureInfo.InvariantCulture);
        txtStrikePrice.Enabled = false;
        ddlOptionType.SelectedIndex = _viewModel.GetOptionTypeIndex(foc.OptionType);
        ddlOptionType.Enabled = false;
        txtLocalSymbol.Text = foc.LocalSymbol;
        txtLocalSymbol.Enabled = false;
        ddlSecurityType.SelectedIndex = _viewModel.GetSecurityTypeIndex(foc.SecurityType);
        ddlSecurityType.Enabled = false;
        ddlCurrency.SelectedIndex = _viewModel.GetCurrencyIndex(foc.Currency);
        ddlCurrency.Enabled = false;
        ddlExchange.SelectedIndex = _viewModel.GetExchangeIndex(foc.Exchange);
        ddlExchange.Enabled = false;
        ddlMultiplier.SelectedIndex = _viewModel.GetMultiplierIndex(foc.Multiplier);
        ddlMultiplier.Enabled = false;
        var wasBinding = _isBinding;
        _isBinding = true;
        try { ddlSymbol.SelectedIndex = _viewModel.Symbols.ToList().FindIndex(symbol => symbol.ShortCode == foc.Symbol); }
        finally { _isBinding = wasBinding; }
        ddlSymbol.Enabled = true;
    }

    enum EditMode
    {
        View,
        Add,
        Change
    }


    /// <summary>
    /// Sets the local symbol text based on the selected symbol and the specified value date.
    /// </summary>
    /// <param name="valueDate">The date used to generate the local symbol. Must be a valid <see cref="DateOnly"/> value.</param>
    void SetLocalSymbol(DateOnly valueDate)
    {
        if (ddlSymbol.SelectedIndex < 0)
            return;
        txtLocalSymbol.Text = FuturesOptionContractReadModel.GetLocalSymbol(
            _viewModel.GetSymbol(ddlSymbol.SelectedIndex).ShortCode,
            valueDate);
    }


    /// <summary>
    /// Sets the description text for the selected financial instrument based on the current input values.
    /// </summary>
    /// <remarks>This method constructs a description string using the selected symbol, option type, contract
    /// month, strike price, and exchange. The description is displayed in the associated text box. If either the symbol
    /// or option type is not selected, the method does nothing.</remarks>
    void SetDescription()
    {
        if (lstFuturesOptionContractIds.SelectedIndices.Count == 0)
            return;
        var foc = _viewModel.GetFuturesOptionContract(lstFuturesOptionContractIds.SelectedIndices[0]);
        txtDescription.Text = foc?.Description ?? string.Empty;
    }

    /// <summary>
    /// Sets the contract ID based on the selected symbol, option type, contract month, and strike price.
    /// </summary>
    /// <remarks>This method updates the contract ID text field by combining the short code of the selected
    /// symbol,  the formatted contract month, the short code of the selected option type, and the strike price.  If the
    /// selected indices for the symbol or option type are invalid, or if the strike price is not  a valid integer, the
    /// method does nothing.</remarks>
    void SetContractId()
    {
        if (_editMode == EditMode.Add)
        {
            txtContractId.Text = ddlSymbol.SelectedIndex >= 0 && ddlOptionType.SelectedIndex >= 0
                && FuturesOptionContractId.TryParseStrike(txtStrikePrice.Text.AsSpan(), out var strike)
                ? FuturesOptionContractId.Create(_viewModel.GetSymbol(ddlSymbol.SelectedIndex).ShortCode,
                    DateOnly.FromDateTime(dtmContractMonth.Value),
                    _viewModel.GetOptionType(ddlOptionType.SelectedIndex).ShortCode == "Call" ? OptionType.Call : OptionType.Put,
                    strike)
                : string.Empty;
            return;
        }
        if (lstFuturesOptionContractIds.SelectedIndices.Count == 0)
            return;
        var foc = _viewModel.GetFuturesOptionContract(lstFuturesOptionContractIds.SelectedIndices[0]);
        txtContractId.Text = foc?.ContractId ?? string.Empty;
    }

    public void Import()
        => throw new NotImplementedException();

    public void Open()
        => throw new NotImplementedException();

    void IFormControl.Resize(Control parentControl)
        => throw new NotImplementedException();

    public void Close()
        => UiExceptionReporter.Observe(((IAsyncFormControl)this).CloseAsync(), nameof(IAsyncFormControl.CloseAsync), this);

    async ValueTask IAsyncFormControl.CloseAsync()
    {
        _closing = true;
        await _viewModel.StopAsync(CancellationToken.None);
    }

    void ddlSymbol_SelectedIndexChanged(object sender, EventArgs e)
    {
        if (_isBinding || ddlSymbol.SelectedIndex < 0)
            return;
        SetLocalSymbol(DateOnly.FromDateTime(dtmContractMonth.Value));
        if (_editMode != EditMode.View)
            return;
        _viewModel.SelectSymbol(ddlSymbol.SelectedIndex);
        UiExceptionReporter.Observe(ReloadContractsAsync(), nameof(ReloadContractsAsync), this);
    }

    void lstFuturesOptionContractIds_SelectedIndexChanged(object sender, EventArgs e)
    {
        if (_isBinding || _closing || _editMode != EditMode.View) return;
        _dataLoaded?.Invoke(CanChangeRemove);
        if (lstFuturesOptionContractIds.SelectedIndices.Count > 0)
            ShowSelectedFuturesOptionContract(lstFuturesOptionContractIds.SelectedIndices[0]);
    }

    void dtmContractMonth_ValueChanged(object sender, EventArgs e)
    {
        var valueDate = new DateOnly(dtmContractMonth.Value.Year, dtmContractMonth.Value.Month, dtmContractMonth.Value.Day);
        SetLocalSymbol(valueDate);
        SetDescription();
        SetContractId();
    }

    void txtStrikePrice_Leave(object sender, EventArgs e)
    {
        SetDescription();
        SetContractId();
    }

    void ddlExchange_SelectedIndexChanged(object sender, EventArgs e)
    {
        SetDescription();
    }

    void ddlOptionType_SelectedIndexChanged(object sender, EventArgs e)
    {
        SetContractId();
        SetDescription();
    }

}

