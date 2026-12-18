using System;
using System.Collections.Generic;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Navigation;
using System.Windows.Shapes;

namespace MaternityManagementSystem.Views
{
    /// <summary>
    /// Interaction logic for PatientsView.xaml
    /// </summary>
    public partial class PatientsView : UserControl
    {
        public PatientsView()
        {
            InitializeComponent();
        }

        private void PatientListView_RegisterPatientRequested(
            object sender,
            EventArgs e)
        {
            PatientListContent.Visibility = Visibility.Collapsed;
            PatientRegistrationContent.Visibility = Visibility.Visible;
        }

        private void PatientRegistrationView_BackToPatientListRequested(
            object sender,
            EventArgs e)
        {
            PatientRegistrationContent.Visibility = Visibility.Collapsed;
            PatientListContent.Visibility = Visibility.Visible;
        }

        private void PatientListView_ArchivedPatientsRequested(
            object sender,
            EventArgs e)
        {
            PatientListContent.Visibility = Visibility.Collapsed;
            ArchivedPatientListContent.Visibility = Visibility.Visible;
        }

        private void ArchivedPatientListView_ActivePatientsRequested(
            object sender,
            EventArgs e)
        {
            ArchivedPatientListContent.Visibility = Visibility.Collapsed;
            PatientListContent.Visibility = Visibility.Visible;
        }
    }
}
