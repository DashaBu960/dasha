using System;
using System.Collections.Generic;
using static DevilWest.Symbol;
using static DevilWest.SlotInfo;
using static DevilWest.SlotStats;
using static DevilWest.TableWeightsSelector;
using System.Linq;
using OfficeOpenXml;
using System.IO;
using System.Reflection;
using System.Windows.Media.Imaging;
using System.Threading;

namespace DevilWest
{
    public class FreeSpinsFeature
    {
        public Dictionary<int, List<Symbol>> CurrentFSReels = FSReelsSets[0];
        public PaylinesCounter PaylinesCounter = new PaylinesCounter();
        public ThreadLocal<Random> Rand = new ThreadLocal<Random>(() => new Random(Guid.NewGuid().GetHashCode()));
        public List<int> StopPositions = new List<int> { 0, 0, 0, 0, 0, 0 };
        // public Symbol InnerSymbolAtCurrentSpin = default;

        private Symbol[,] _matrix = new Symbol[SlotHeight, SlotWidth];
        private int[,] _multiplierMatrix = new int[SlotHeight, SlotWidth];
        private Symbol[,] _wildMatrix = new Symbol[SlotHeight, SlotWidth];
        private List<(int, int)> _positionsOfMultiplierMatrixNeedsToBeClearedAfterSpin = new List<(int, int)>();

        private Symbol _activatedSymbol = default;
        private int _currentMultiplierOfChosenSymbol = 1;
        private int _freeSpinsAmount = 0;
        private int _totalWin;
        private int _currentFSNumber = 0;
        private const int RetriggerFreeSpinsAmount = 10; // сколько вращений добавляет ретриггер
        private const int ScattersAmountToRetrigger = 3; // сколько Tomb нужно для ретриггера


        public void StartFeature(out int totalWin, int scattersAmount)
        {
            _positionsOfMultiplierMatrixNeedsToBeClearedAfterSpin.Clear();
            ClearMatrix();
            ClearMultiplierMatrix();
            _totalWin = 0;
            _activatedSymbol = TableWeightsSelector.GetRandomObjectFromTableWithWeights(WeightsToChooseSymbol, Rand);
            _currentMultiplierOfChosenSymbol = TableWeightsSelector.GetRandomObjectFromTableWithWeights(ChosenSymbolsMultipliers, Rand);
            _freeSpinsAmount = StartFreeSpinsAmount[scattersAmount];
            // случайная добавка вращений отключена (была в прошлой игре)
            // _freeSpinsAmount += TableWeightsSelector.GetRandomObjectFromTableWithWeights(AdditionalFSAmountsTable, Rand);
            _currentFSNumber = 0;
            for (_currentFSNumber = 0; _currentFSNumber < _freeSpinsAmount; _currentFSNumber++)
            {
                MakeASpin(out int win);
                if (win + _totalWin >= MAXWIN)
                {
                    win = MAXWIN - _totalWin;
                    _totalWin = MAXWIN;
                    AddWinTo(win, WinsPerFreeSpin);
                    break;
                }
                else
                {
                    AddWinTo(win, WinsPerFreeSpin);
                    _totalWin += win;
                }
            }
            Interlocked.Add(ref FSCount, _freeSpinsAmount);
            totalWin = _totalWin;
            if (totalWin >= MAXWIN)
            {
                totalWin = MAXWIN;
            }
            AddWinTo(GetSymbolCountFromMatrix(Tomb), WildsAmountInTheEndOfFSRound);
            // статистика: выигрыш раунда по выбранному расширяющемуся символу
            AddFSRoundWinForChosenSymbol(_activatedSymbol, totalWin);
        }


        public void StartFeatureWithShowingDetails(out int totalWin, int scattersAmount)
        {
            Console.Clear();
            _positionsOfMultiplierMatrixNeedsToBeClearedAfterSpin.Clear();
            ClearMatrix();
            ClearMultiplierMatrix();
            _totalWin = 0;
            _activatedSymbol = TableWeightsSelector.GetRandomObjectFromTableWithWeights(WeightsToChooseSymbol, Rand);
            _currentMultiplierOfChosenSymbol = TableWeightsSelector.GetRandomObjectFromTableWithWeights(ChosenSymbolsMultipliers, Rand);
            Console.WriteLine($"Current mult of {_activatedSymbol} = {_currentMultiplierOfChosenSymbol}");
            int startFreeSpinsAmount = StartFreeSpinsAmount[scattersAmount];
            // случайная добавка вращений отключена (была в прошлой игре)
            // int additionalFreeSpinsAmount = TableWeightsSelector.GetRandomObjectFromTableWithWeights(AdditionalFSAmountsTable, Rand);
            int additionalFreeSpinsAmount = 0;
            _freeSpinsAmount = startFreeSpinsAmount + additionalFreeSpinsAmount;
            _currentFSNumber = 0;
            Console.WriteLine($"{startFreeSpinsAmount} + {additionalFreeSpinsAmount} = {_freeSpinsAmount}FS are awarded");
            for (_currentFSNumber = 0; _currentFSNumber < _freeSpinsAmount; _currentFSNumber++)
            {
                Console.WriteLine($"Spin #{_currentFSNumber}");
                MakeASpinWithShowingDetails(out int win);
                if (win + _totalWin >= MAXWIN)
                {
                    win = MAXWIN - _totalWin;
                    _freeSpinsAmount = 0;
                    _totalWin = MAXWIN;
                    AddWinTo(win, WinsPerFreeSpin);
                    break;
                }
                else
                {
                    AddWinTo(win, WinsPerFreeSpin);
                    _totalWin += win;
                }
            }
            FSCount += _freeSpinsAmount;
            totalWin = _totalWin;
            if (totalWin >= MAXWIN)
            {
                totalWin = MAXWIN;
            }
        }

        private void MakeASpin(out int win)
        {
            win = 0;
            ChooseCurrentFSReelSet();
            GenerateNewMatrix(CurrentFSReels);
            // SetInnersSymbolsDuringFS();
            // RealizeInnerSymbols();
          //  RealizeMultiplierMatrix();
            TryRetrigger();
            int paylinesWin = PaylinesCounter.GetPaylinesWins(_matrix, _multiplierMatrix);
            // множитель фриспина отключён (был в прошлой игре)
            // int fsMultiplier = TableWeightsSelector.GetRandomObjectFromTableWithWeights(FSMultipliersTable, Rand);
            // win = paylinesWin * fsMultiplier;
            // выигрыш расширяющегося символа (платит по всем линиям, барабаны не обязаны стоять рядом)
            int expandingSymbolWin = GetExpandingSymbolWin(true);
            // выплата за скаттеры (Tomb) во фриспинах
            int scatterWin = GetScatterWin();
            // итоговый выигрыш спина = линии + расширяющийся символ + скаттеры
            win = paylinesWin + expandingSymbolWin + scatterWin;
            ClearMultiplierMatrixOutOfSymbolsMulties();
        }

        // Ретриггер: если во время фриспинов выпало 3 и более Tomb (скаттер), добавляется ещё 10 вращений.
        // Цикл во StartFeature сравнивает счётчик с _freeSpinsAmount на каждой итерации, поэтому добавка учитывается сразу.
        private bool TryRetrigger()
        {
            if (GetSymbolCountFromMatrix(Tomb) >= ScattersAmountToRetrigger)
            {
                _freeSpinsAmount += RetriggerFreeSpinsAmount;
                return true;
            }
            return false;
        }

        // Выплата за скаттеры (Tomb) во фриспинах: как и в базовой игре, платит PayTable[Tomb][количество - 1]
        // при 3 и более Tomb на экране (где угодно, независимо от линий).
        private int GetScatterWin()
        {
            int scattersAmount = GetSymbolCountFromMatrix(Tomb);
            if (scattersAmount < ScattersAmountToRetrigger)
                return 0;
            return PayTable[Tomb][Math.Min(scattersAmount, SlotWidth) - 1];
        }

        // Расширяющийся символ: считаем барабаны, на которых он выпал. Если их достаточно для выигрыша
        // (выплата в пейтейбле для такого количества больше нуля), символ расширяется на эти барабаны
        // и платит по всем линиям: PayTable[символ][число барабанов - 1] * количество линий.
        private int GetExpandingSymbolWin(bool recordStats)
        {
            int reelsWithSymbol = 0;
            for (int i = 0; i < SlotWidth; i++)
            {
                for (int j = 0; j < SlotHeight; j++)
                {
                    if (_matrix[j, i] == _activatedSymbol)
                    {
                        reelsWithSymbol++;
                        break;
                    }
                }
            }
            if (reelsWithSymbol == 0)
                return 0;
            int expandingWin = PayTable[_activatedSymbol][reelsWithSymbol - 1] * Paylines.Count;
            // статистика для таблицы RTP расширяющихся символов (в режиме с выводом деталей не пишем)
            if (recordStats && expandingWin > 0)
                AddExpandingSymbolWin(_activatedSymbol, reelsWithSymbol, expandingWin);
            return expandingWin;
        }

        private void MakeASpinWithShowingDetails(out int win)
        {
            win = 0;
            ChooseCurrentFSReelSet();
            GenerateNewMatrix(CurrentFSReels);
            // SetInnersSymbolsDuringFS();
            // RealizeInnerSymbols();
            RealizeMultiplierMatrix();
            ShowMatrix(_matrix);
            if (TryRetrigger())
            {
                Console.WriteLine($"Retrigger! +{RetriggerFreeSpinsAmount} FS, total FS = {_freeSpinsAmount}");
            }
            int paylinesWin = PaylinesCounter.GetPaylinesWinsWithShowingDetails(_matrix, _multiplierMatrix);
            if (paylinesWin > 0)
            {
                ShowMultiplierMatrix();
            }
            // множитель фриспина отключён (был в прошлой игре)
            // int fsMultiplier = TableWeightsSelector.GetRandomObjectFromTableWithWeights(FSMultipliersTable, Rand);
            // Console.WriteLine($"FS multiplier = {fsMultiplier}");
            int expandingSymbolWin = GetExpandingSymbolWin(false);
            Console.WriteLine($"Expanding symbol {_activatedSymbol}, expanding win = {expandingSymbolWin}");
            int scatterWin = GetScatterWin();
            Console.WriteLine($"Scatter win = {scatterWin}");
            Console.ReadKey();
            // итоговый выигрыш спина = линии + расширяющийся символ + скаттеры
            win = paylinesWin + expandingSymbolWin + scatterWin;
            ClearMultiplierMatrixOutOfSymbolsMulties();
        }

        //public void SetInnersSymbolsDuringFS()
        //{
        //    InnerSymbolAtCurrentSpin = TableWeightsSelector.GetRandomObjectFromTableWithWeights(InnerReelSetsFS[CurrentFSReels], Rand);
        //}

        //public void RealizeInnerSymbols()
        //{
        //    for (int i = 0; i < SlotWidth; i++)
        //    {
        //        for (int j = 0; j < SlotHeight; j++)
        //        {
        //            if (_matrix[j, i] == Inner)
        //            {
        //                _matrix[j, i] = InnerSymbolAtCurrentSpin;
        //            }
        //        }
        //    }
        //}

        public void RealizeMultiplierMatrix()
        {
            for (int i = 0; i < SlotHeight; i++)
            {
                for (int j = 0; j < SlotWidth; j++)
                {
                    if (_matrix[i, j] == Tomb && _multiplierMatrix[i, j] == 1)
                    {
                        _multiplierMatrix[i, j] = TableWeightsSelector.GetRandomObjectFromTableWithWeights(WildsMultipliersOfFS, Rand);
                    }
                    else if (_matrix[i, j] == _activatedSymbol)
                    {
                        _multiplierMatrix[i, j] = _currentMultiplierOfChosenSymbol;
                        _positionsOfMultiplierMatrixNeedsToBeClearedAfterSpin.Add((i, j));
                    }
                }
            }
        }

        public void ChooseCurrentFSReelSet()
        {
            // CurrentFSReels = TableWeightsSelector.GetRandomObjectFromTableWithWeights(FSReelsWeights, Rand);
            CurrentFSReels = FSReelsSets[0];
        }

        public void GenerateNewMatrix(Dictionary<int, List<Symbol>> reelSet)
        {
            GenerateNewStopPositions(reelSet);
            for (int i = 0; i < SlotWidth; i++)
            {
                for (int j = 0; j < SlotHeight; j++)
                {
                   // if (_matrix[j, i] != Tomb)
                    _matrix[j, i] = reelSet[i][(StopPositions[i] + j) % reelSet[i].Count];
                }
            }
        }

        public void GenerateNewStopPositions(Dictionary<int, List<Symbol>> reelSet)
        {
            for (int i = 0; i < SlotWidth; i++)
            {
                StopPositions[i] = Rand.Value.Next(0, reelSet[i].Count);
            }
        }

        public int GetSymbolCountFromMatrix(Symbol symbol)
        {
            int result = 0;
            for (int i = 0; i < SlotWidth; i++)
            {
                for (int j = 0; j < SlotHeight; j++)
                {
                    if (_matrix[j, i] == symbol)
                    {
                        result++;
                    }

                }
            }
            return result;
        }

        public void ClearMultiplierMatrix()
        {
            for (int i = 0; i < SlotHeight; i++)
            {
                for (int j = 0; j < SlotWidth; j++)
                {
                    _multiplierMatrix[i, j] = 1;
                }
            }
        }

        public void ClearMultiplierMatrixOutOfSymbolsMulties()
        {
            foreach (var item in _positionsOfMultiplierMatrixNeedsToBeClearedAfterSpin)
            {
                _multiplierMatrix[item.Item1, item.Item2] = 1;
            }
            _positionsOfMultiplierMatrixNeedsToBeClearedAfterSpin.Clear();
        }

        public void ClearMatrix()
        {
            for (int i = 0; i < SlotHeight; i++)
            {
                for (int j = 0; j < SlotWidth; j++)
                {
                    _matrix[i, j] = Blank;
                }
            }
        }

        public void ShowMultiplierMatrix()
        {
            Console.WriteLine($"Multiplier Matrix: ");
            for (int i = 0; i < SlotHeight; i++)
            {
                for (int j = 0; j < SlotWidth; j++)
                {
                    Console.Write($"{_multiplierMatrix[i, j]}  ");
                }
                Console.WriteLine();
            }
        }
    }
}